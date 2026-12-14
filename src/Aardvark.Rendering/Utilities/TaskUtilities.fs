#if COMPILED
namespace System.Threading.Tasks
#else
open System.Threading.Tasks
#endif

open System
open System.Threading


[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Thread =
    
    let create (thread : unit -> unit) =
        let t = new Thread(ThreadStart(thread), IsBackground = true)
        t.Start()
        t

    let start (thread : unit -> unit) =
        let t = new Thread(ThreadStart(thread), IsBackground = true)
        t.Start()


type TaskResult<'a> =
    | Completed of 'a
    | Cancelled
    | Faulted of exn

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Task =
    
    let private (|ForAll|_|) (pattern : 'a -> Option<unit>) (l : list<'a>) =
        if l |> List.forall(fun v -> Option.isSome (pattern v)) then
            Some ()
        else
            None

    let rec private (|AggregateExn|_|) (e : exn) =
        match e with
            | :? AggregateException as e ->
                e.InnerExceptions 
                    |> Seq.toList 
                    |> List.collect (fun e ->
                        match e with
                            | AggregateExn e -> e
                            | _ -> [e]
                    )
                    |> Some
            | _ ->
                None

    let rec private (|CancelledExn|_|) (e : exn) =
        match e with
            | :? OperationCanceledException -> Some ()
            | AggregateExn (ForAll (|CancelledExn|_|)) -> Some ()
            | _ ->
                None

    let pollResult (t : Task<'a>) =
        if t.IsCanceled then Some Cancelled
        elif t.IsFaulted then Some (Faulted t.Exception)
        elif t.IsCompleted then Some (Completed t.Result)
        else None
        
    let getResult (t : Task<'a>) =
        if t.IsCanceled then Cancelled
        elif t.IsFaulted then Faulted t.Exception
        elif t.IsCompleted then Completed t.Result
        else
            try 
                Completed t.Result
            with 
                | CancelledExn -> Cancelled
                | AggregateExn [e] -> Faulted e
                | e -> Faulted e

    let inline status (t : Task) = t.Status 

    let inline create (value : 'a) = Task.FromResult(value)
    
    let map (mapping : 'a -> 'b) (task : Task<'a>) =
        task.ContinueWith(fun (t : Task<'a>) -> 
            match getResult t with
                | Completed v -> mapping v
                | Cancelled -> raise <| OperationCanceledException()
                | Faulted e -> raise e
        )
    
    let mapInline (mapping : 'a -> 'b) (task : Task<'a>) =
        let cont (t : Task<'a>) =
            match getResult t with
                | Completed v -> mapping v
                | Cancelled -> raise <| OperationCanceledException()
                | Faulted e -> raise e
        task.ContinueWith(System.Func<_,_>(cont), TaskContinuationOptions.ExecuteSynchronously)

    let map2 (mapping : 'a -> 'b -> 'c) (l : Task<'a>) (r : Task<'b>) =
        Task.WhenAll(l, r).ContinueWith(fun (_ : Task) ->
            match getResult l, getResult r with
                | Completed l, Completed r -> mapping l r
                | Faulted l, Faulted r -> raise <| AggregateException(l,r)
                | Faulted l, _ -> raise l
                | _, Faulted r -> raise r
                | _ -> raise <| OperationCanceledException()
        )

    let private invokeMapping (tcs : TaskCompletionSource<'b>) (mapping : 'a -> Task<'b>) (value : 'a) =
        try
            let inner = mapping value
            if isNull inner then
                tcs.SetException(InvalidOperationException("The task returned by the mapping function was null."))
            inner
        with e ->
            tcs.SetException e
            null

    /// Invokes the mapping exactly once when the antecedent completes successfully and returns a task
    /// that reaches exactly one terminal state by propagating the inner result, fault, or cancellation.
    /// Antecedent faults and cancellations are propagated without invoking the mapping. Synchronous mapping
    /// exceptions fault the returned task, while a null inner task faults it with an InvalidOperationException.
    let bind (mapping : 'a -> Task<'b>) (task : Task<'a>) =
        let tcs = TaskCompletionSource<'b>()

        let cont (v : Task<'a>) =
            match getResult v with
                | Cancelled ->
                    tcs.SetCanceled()
                | Faulted e ->
                    tcs.SetException e
                | Completed v ->
                    let inner = invokeMapping tcs mapping v
                    if not <| isNull inner then
                        inner.ContinueWith (fun (v : Task<'b>) ->
                            match getResult v with
                                | Cancelled -> tcs.SetCanceled()
                                | Faulted e -> tcs.SetException e
                                | Completed v -> tcs.SetResult v
                        ) |> ignore

        task.ContinueWith(System.Action<_>(cont)) |> ignore
        tcs.Task

    let mapN (mapping : 'a[] -> 'b) (tasks : #seq<Task<'a>>) =
        Task.WhenAll(Seq.toArray tasks).ContinueWith (fun (t : Task<'a[]>) ->
            match getResult t with
                | Cancelled -> raise <| OperationCanceledException()
                | Faulted e -> raise e
                | Completed v -> mapping v
        )

    let lift (t : Task) =
        let cont (t : Task) =
            if t.IsCanceled then raise <| OperationCanceledException()
            elif t.IsFaulted then raise <| t.Exception
            elif t.IsCompleted then ()
            else
                try t.Wait()
                with 
                    | CancelledExn -> raise <| OperationCanceledException()
                    | AggregateExn [e] -> raise e
                    | e -> raise e

        t.ContinueWith (System.Func<Task, unit>(cont), TaskContinuationOptions.ExecuteSynchronously)

    let ignore (t : Task<'a>) =
        let cont (t : Task<'a>) =
            if t.IsCanceled then raise <| OperationCanceledException()
            elif t.IsFaulted then raise <| t.Exception
            elif t.IsCompleted then ()
            else
                try t.Wait()
                with 
                    | CancelledExn -> raise <| OperationCanceledException()
                    | AggregateExn [e] -> raise e
                    | e -> raise e
        t.ContinueWith (System.Func<Task<'a>, unit>(cont), TaskContinuationOptions.ExecuteSynchronously)

    let inline zip (l : Task<'a>) (r : Task<'b>) = map2 (fun a b -> (a,b)) l r

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module List =
    let rec mapT (mapping : 'a -> Task<'b>) (l : list<'a>) : Task<list<'b>> =
        match l with
            | [] -> 
                Task.create []

            | [e] -> 
                e |> mapping |> Task.mapInline List.singleton

            | [l;r] ->
                Task.map2 (fun l r -> [l;r]) (mapping l) (mapping r)

            | _ ->
                // The recursive call handles only the final pair.
                let heads = Array.zeroCreate<Task<'b>> (List.length l - 2)
                let mutable remaining = l
                for i in 0 .. heads.Length - 1 do
                    heads.[i] <- mapping remaining.Head
                    remaining <- remaining.Tail
                let mutable result = mapT mapping remaining
                for i in heads.Length - 1 .. -1 .. 0 do
                    result <- Task.map2 (fun a b -> a :: b) heads.[i] result
                result

    let rec collectT (mapping : 'a -> Task<list<'b>>) (l : list<'a>) : Task<list<'b>> =
        match l with
            | [] -> 
                Task.create []
                
            | [e] -> 
                e |> mapping
                
            | [l;r] ->
                Task.map2 (@) (mapping l) (mapping r)

            | _ ->
                let heads = Array.zeroCreate<'a> (List.length l - 2)
                let mutable remaining = l
                for i in 0 .. heads.Length - 1 do
                    heads.[i] <- remaining.Head
                    remaining <- remaining.Tail
                let mutable result = collectT mapping remaining
                for i in heads.Length - 1 .. -1 .. 0 do
                    let h = mapping heads.[i]
                    result <- Task.map2 (fun a b -> a @ b) h result
                result

    let rec chooseT (mapping : 'a -> Task<Option<'b>>) (l : list<'a>) : Task<list<'b>> =
        match l with
            | [] -> 
                Task.create []
                
            | [e] -> 
                e |> mapping |> Task.mapInline Option.toList
                
            | [l;r] ->
                let concat (l : Option<'b>) (r : Option<'b>) =
                    match l, r with
                        | Some l, Some r -> [l;r]
                        | Some v, None | None, Some v -> [v]
                        | None, None -> []

                Task.map2 concat (mapping l) (mapping r)

            | _ ->
                let heads = Array.zeroCreate<'a> (List.length l - 2)
                let mutable remaining = l
                for i in 0 .. heads.Length - 1 do
                    heads.[i] <- remaining.Head
                    remaining <- remaining.Tail
                let mutable result = chooseT mapping remaining
                for i in heads.Length - 1 .. -1 .. 0 do
                    let h = mapping heads.[i]
                    let prepend (h : Option<'b>) (t : list<'b>) =
                        match h with
                            | Some h -> h :: t
                            | None -> t
                    result <- Task.map2 prepend h result
                result

    let rec filterT (mapping : 'a -> Task<bool>) (l : list<'a>) : Task<list<'a>> =
        chooseT (fun v -> mapping v |> Task.map (function true -> Some v | _ -> None)) l