namespace Aardvark.Rendering.Tests.Utilities

open System
open System.Threading
open System.Threading.Tasks
open Aardvark.Rendering.Tests
open Expecto

module TaskUtilities =

    module private Cases =

        let private timeout = TimeSpan.FromSeconds 2.0

        let private waitForCompletion (task : Task) =
            let timeoutTask = Task.Delay timeout
            let completed = Task.WhenAny(task, timeoutTask).GetAwaiter().GetResult()
            Expect.isTrue (obj.ReferenceEquals(completed, task)) "Task did not complete within the timeout"

        let private getResult (task : Task<'T>) =
            waitForCompletion task
            task.GetAwaiter().GetResult()

        let private getException (task : Task<'T>) =
            waitForCompletion task
            let error =
                try
                    task.GetAwaiter().GetResult() |> ignore
                    None
                with e ->
                    Some e

            match error with
                | Some e -> e
                | None -> failtest "Expected the task to fault"

        let private waitUntil (condition : unit -> bool) =
            Expect.isTrue (SpinWait.SpinUntil(Func<bool>(condition), timeout)) "Condition was not reached within the timeout"

        let completedAntecedent() =
            let mutable calls = 0

            let result =
                Task.FromResult 21
                |> Task.bind (fun value ->
                    Interlocked.Increment &calls |> ignore
                    Task.FromResult (value * 2)
                )

            Expect.equal (getResult result) 42 "Unexpected result"
            Expect.equal (Volatile.Read &calls) 1 "Mapper was not invoked exactly once"

        let asynchronousAntecedentAndInner() =
            let source = TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)
            let inner = TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)
            let mutable calls = 0
            let mutable mappedValue = 0

            let result =
                source.Task
                |> Task.bind (fun value ->
                    Volatile.Write(&mappedValue, value)
                    Interlocked.Increment &calls |> ignore
                    inner.Task
                )

            Expect.isFalse result.IsCompleted "Bind completed before the antecedent"
            Expect.equal (Volatile.Read &calls) 0 "Mapper ran before the antecedent completed"

            source.SetResult 21
            waitUntil (fun () -> Volatile.Read &calls = 1)

            Expect.equal (Volatile.Read &mappedValue) 21 "Mapper received the wrong value"
            Expect.isFalse result.IsCompleted "Bind completed before the inner task"

            inner.SetResult 42
            Expect.equal (getResult result) 42 "Unexpected asynchronous result"
            Expect.equal (Volatile.Read &calls) 1 "Mapper was not invoked exactly once"

        let synchronousMapperException() =
            let expected = InvalidOperationException "mapper failed"
            let mutable calls = 0

            let result : Task<int> =
                Task.FromResult 1
                |> Task.bind (fun _ ->
                    Interlocked.Increment &calls |> ignore
                    raise expected
                )

            let actual = getException result
            Expect.isTrue (obj.ReferenceEquals(actual, expected)) "Mapper exception identity was not preserved"
            Expect.equal (Volatile.Read &calls) 1 "Mapper was not invoked exactly once"

        let nullInnerTask() =
            let mutable calls = 0

            let result : Task<int> =
                Task.FromResult 1
                |> Task.bind (fun _ ->
                    Interlocked.Increment &calls |> ignore
                    null
                )

            let error = getException result
            Expect.isTrue (error :? InvalidOperationException) "Unexpected exception for a null inner task"
            Expect.equal error.Message "The task returned by the mapping function was null." "Unexpected null-inner exception message"
            Expect.equal (Volatile.Read &calls) 1 "Mapper was not invoked exactly once"

        let antecedentFault() =
            let expected = InvalidOperationException "source failed"
            let source = Task.FromException<int> expected
            let mutable calls = 0

            let result =
                source
                |> Task.bind (fun value ->
                    Interlocked.Increment &calls |> ignore
                    Task.FromResult value
                )

            let actual = getException result
            Expect.isTrue (actual :? AggregateException) "Antecedent fault was not propagated as an aggregate"
            Expect.isTrue (obj.ReferenceEquals((actual :?> AggregateException).InnerException, expected)) "Antecedent exception changed"
            Expect.equal (Volatile.Read &calls) 0 "Mapper ran for a faulted antecedent"

        let antecedentCancellation() =
            use cancellation = new CancellationTokenSource()
            cancellation.Cancel()
            let source = Task.FromCanceled<int> cancellation.Token
            let mutable calls = 0

            let result =
                source
                |> Task.bind (fun value ->
                    Interlocked.Increment &calls |> ignore
                    Task.FromResult value
                )

            waitForCompletion result
            Expect.isTrue result.IsCanceled "Antecedent cancellation was not propagated"
            Expect.equal (Volatile.Read &calls) 0 "Mapper ran for a canceled antecedent"

        let innerFault() =
            let expected = InvalidOperationException "inner failed"
            let inner = Task.FromException<int> expected
            let mutable calls = 0

            let result =
                Task.FromResult 1
                |> Task.bind (fun _ ->
                    Interlocked.Increment &calls |> ignore
                    inner
                )

            let actual = getException result
            Expect.isTrue (actual :? AggregateException) "Inner fault was not propagated as an aggregate"
            Expect.isTrue (obj.ReferenceEquals((actual :?> AggregateException).InnerException, expected)) "Inner exception changed"
            Expect.equal (Volatile.Read &calls) 1 "Mapper was not invoked exactly once"

        let innerCancellation() =
            use cancellation = new CancellationTokenSource()
            cancellation.Cancel()
            let inner = Task.FromCanceled<int> cancellation.Token
            let mutable calls = 0

            let result =
                Task.FromResult 1
                |> Task.bind (fun _ ->
                    Interlocked.Increment &calls |> ignore
                    inner
                )

            waitForCompletion result
            Expect.isTrue result.IsCanceled "Inner cancellation was not propagated"
            Expect.equal (Volatile.Read &calls) 1 "Mapper was not invoked exactly once"

    module private Lists =

        type private Scheduler() =
            inherit TaskScheduler()
            let queue = Collections.Generic.Queue<Task>()
            let events = ResizeArray<string>()
            override _.GetScheduledTasks() = queue.ToArray() :> seq<Task>
            override _.QueueTask task = events.Add "queue"; queue.Enqueue task
            override _.TryExecuteTaskInline(_, _) = events.Add "inline"; false
            member _.Events = List.ofSeq events
            member x.Drain() =
                while queue.Count > 0 do
                    events.Add "execute"
                    x.TryExecuteTask(queue.Dequeue()) |> ignore
            member x.Run(action : unit -> 'T) =
                let entry = Task.Factory.StartNew(Func<'T>(action), CancellationToken.None, TaskCreationOptions.None, x)
                x.Drain()
                entry.GetAwaiter().GetResult()

        let private order forward n =
            if forward || n < 3 then [0 .. n - 1]
            else [n - 2; n - 1] @ [n - 3 .. -1 .. 0]

        let private same expected actual context =
            Expect.isTrue (obj.ReferenceEquals(expected, actual)) context

        // Original continuation trees, used only with bounded small inputs.
        let rec private legacyMapT mapping input =
            match input with
            | [] -> Task.create []
            | [e] -> mapping e |> Task.mapInline List.singleton
            | [l; r] -> Task.map2 (fun l r -> [l; r]) (mapping l) (mapping r)
            | h :: t ->
                let h = mapping h
                let t = legacyMapT mapping t
                Task.map2 (fun a b -> a :: b) h t

        let rec private legacyCollectT mapping input =
            match input with
            | [] -> Task.create []
            | [e] -> mapping e
            | [l; r] -> Task.map2 (@) (mapping l) (mapping r)
            | h :: t ->
                let t = legacyCollectT mapping t
                let h = mapping h
                Task.map2 (fun a b -> a @ b) h t

        let rec private legacyChooseT mapping input =
            match input with
            | [] -> Task.create []
            | [e] -> mapping e |> Task.mapInline Option.toList
            | [l; r] ->
                let concat l r =
                    match l, r with
                    | Some l, Some r -> [l; r]
                    | Some v, None | None, Some v -> [v]
                    | None, None -> []
                Task.map2 concat (mapping l) (mapping r)
            | h :: t ->
                let t = legacyChooseT mapping t
                let h = mapping h
                Task.map2 (fun h t -> match h with Some h -> h :: t | None -> t) h t

        let private legacyFilterT mapping input =
            legacyChooseT (fun value -> mapping value |> Task.map (function true -> Some value | _ -> None)) input

        let private successes name forward (actual : (int -> Task<'T>) -> int list -> Task<int list>) reference valueOf expected =
            for n in [0; 1; 2; 3; 5; 16; 127] do
                for deferred in [false; true] do
                    for reverse in [false; true] do
                        let context = $"operation={name}, count={n}, deferred={deferred}, reverse completion={reverse}"
                        let run (build : (int -> Task<'T>) -> int list -> Task<int list>) =
                            let scheduler = Scheduler()
                            let sources = Array.init n (fun _ -> TaskCompletionSource<'T>())
                            if not deferred then for i in 0 .. n - 1 do sources.[i].SetResult(valueOf i)
                            let calls = ResizeArray<int>()
                            let result = scheduler.Run(fun () -> build (fun i -> calls.Add i; sources.[i].Task) [0 .. n - 1])
                            Expect.equal result.IsCompleted (not deferred || n = 0) (context + ": completion before inputs")
                            if deferred then
                                for i in (if reverse then [n - 1 .. -1 .. 0] else [0 .. n - 1]) do
                                    sources.[i].SetResult(valueOf i)
                                    scheduler.Drain()
                            Expect.isTrue result.IsCompleted (context + ": all inputs complete")
                            Expect.equal (List.ofSeq calls) (order forward n) (context + ": mapper order and count")
                            Expect.sequenceEqual (result.GetAwaiter().GetResult()) (expected [0 .. n - 1]) (context + ": values and result order")
                            scheduler.Events
                        Expect.equal (run actual) (run reference) (context + ": continuation scheduling trace")

        let smallResults() =
            successes "mapT" true List.mapT legacyMapT (fun i -> 3 * i + 1) (List.map (fun i -> 3 * i + 1))
            successes "collectT" false List.collectT legacyCollectT (fun i -> if i % 3 = 0 then [] else [i; -i]) (List.collect (fun i -> if i % 3 = 0 then [] else [i; -i]))
            successes "chooseT" false List.chooseT legacyChooseT (fun i -> if i % 2 = 0 then Some i else None) (List.filter (fun i -> i % 2 = 0))
            successes "filterT" false List.filterT legacyFilterT (fun i -> i % 2 = 0) (List.filter (fun i -> i % 2 = 0))

        type private FailureShape =
            | Aggregate of FailureShape list
            | Leaf of Type * string * bool

        let rec private shape (known : exn list) (error : exn) =
            match error with
            | :? AggregateException as aggregate -> Aggregate(aggregate.InnerExceptions |> Seq.map (shape known) |> Seq.toList)
            | _ -> Leaf(error.GetType(), error.Message, known |> List.exists (fun e -> obj.ReferenceEquals(e, error)))

        let private failures name (actual : (int -> Task<'T>) -> int list -> Task<int list>) reference valueOf =
            for n in [1; 2; 3; 5] do
                for index in 0 .. n - 1 do
                    for mode in ["fault"; "cancel"; "faulted cancellation"; "two faults"; "fault and cancel"] do
                        for deferred in [false; true] do
                            let context = $"operation={name}, count={n}, index={index}, mode={mode}, deferred={deferred}"
                            let first = ApplicationException("first")
                            let second = InvalidOperationException("second")
                            let canceled = OperationCanceledException("faulted cancellation")
                            let run (build : (int -> Task<'T>) -> int list -> Task<int list>) =
                                let scheduler = Scheduler()
                                let sources = Array.init n (fun _ -> TaskCompletionSource<'T>())
                                let finish i =
                                    if i = index then
                                        if mode = "cancel" then sources.[i].SetCanceled()
                                        elif mode = "faulted cancellation" then sources.[i].SetException canceled
                                        else sources.[i].SetException first
                                    elif i = (index + 1) % n && mode = "two faults" then sources.[i].SetException second
                                    elif i = (index + 1) % n && mode = "fault and cancel" then sources.[i].SetCanceled()
                                    else sources.[i].SetResult(valueOf i)
                                if not deferred then for i in 0 .. n - 1 do finish i
                                let calls = ResizeArray<int>()
                                let result = scheduler.Run(fun () -> build (fun i -> calls.Add i; sources.[i].Task) [0 .. n - 1])
                                if deferred then
                                    for i in n - 1 .. -1 .. 0 do finish i; scheduler.Drain()
                                Expect.isTrue result.IsCompleted (context + ": terminal result")
                                let error = try result.GetAwaiter().GetResult() |> ignore; None with e -> Some(shape [first; second; canceled] e)
                                result.Status, error, List.ofSeq calls, scheduler.Events
                            Expect.equal (run actual) (run reference) (context + ": state, aggregate shape, exception identity, mapping and scheduling")

        let terminalStates() =
            failures "mapT" List.mapT legacyMapT id
            failures "collectT" List.collectT legacyCollectT List.singleton
            failures "chooseT" List.chooseT legacyChooseT Some
            failures "filterT" List.filterT legacyFilterT (fun _ -> true)

        let private synchronous name forward (actual : (int -> Task<'T>) -> int list -> Task<int list>) reference valueOf =
            for n in [1; 2; 3; 5; 8] do
                for index in 0 .. n - 1 do
                    for nullTask in [false; true] do
                        let context = $"operation={name}, count={n}, index={index}, null task={nullTask}"
                        let expected = ApplicationException(context)
                        let run (build : (int -> Task<'T>) -> int list -> Task<int list>) =
                            let calls = ResizeArray<int>()
                            let scheduler = Scheduler()
                            let mutable thrown = None
                            let mutable returnedNull = false
                            try
                                let mapping i =
                                    calls.Add i
                                    if i = index then
                                        if nullTask then null else raise expected
                                    else Task.FromResult(valueOf i)
                                let result = scheduler.Run(fun () -> build mapping [0 .. n - 1])
                                returnedNull <- isNull result
                            with e ->
                                if not nullTask then same expected e (context + ": synchronous exception identity")
                                thrown <- Some(shape [expected] e)
                            if not nullTask then
                                let expectedOrder = order forward n
                                let prefix = (expectedOrder |> List.takeWhile ((<>) index)) @ [index]
                                Expect.equal (List.ofSeq calls) prefix (context + ": first synchronous mapper failure")
                            thrown, returnedNull, List.ofSeq calls, scheduler.Events
                        Expect.equal (run actual) (run reference) (context + ": construction failure and scheduling")

        let synchronousFailures() =
            synchronous "mapT" true List.mapT legacyMapT id
            synchronous "collectT" false List.collectT legacyCollectT List.singleton
            synchronous "chooseT" false List.chooseT legacyChooseT Some
            synchronous "filterT" false List.filterT legacyFilterT (fun _ -> true)

        let singletonIdentity() =
            use cancellation = new CancellationTokenSource()
            cancellation.Cancel()
            let pending = TaskCompletionSource<int list>()
            let error = ApplicationException("singleton")
            for task in [Task.FromResult [3; 5]; pending.Task; Task.FromException<int list> error; Task.FromCanceled<int list> cancellation.Token; null] do
                let mutable calls = 0
                let result = List.collectT (fun value -> calls <- calls + 1; Expect.equal value 7 "Singleton mapper input"; task) [7]
                same task result "collectT singleton retains exact mapper task identity, including null"
                Expect.equal calls 1 "Singleton mapper count"
            pending.SetResult [7]

        let private large name forward (build : (int -> Task<'T>) -> int list -> Task<int list>) valueOf expected n deferred =
            let context = $"operation={name}, count={n}, deferred={deferred}"
            let scheduler = Scheduler()
            let sources = Array.init n (fun _ -> TaskCompletionSource<'T>())
            if not deferred then for i in 0 .. n - 1 do sources.[i].SetResult(valueOf i)
            let mutable calls = 0
            let mapping i =
                let expectedIndex = if forward then calls elif calls = 0 then n - 2 elif calls = 1 then n - 1 else n - 1 - calls
                if i <> expectedIndex then failtestf "%s: mapper %d received %d instead of %d" context calls i expectedIndex
                calls <- calls + 1
                sources.[i].Task
            let result = scheduler.Run(fun () -> build mapping [0 .. n - 1])
            Expect.equal calls n (context + ": mapper count")
            if deferred then
                Expect.isFalse result.IsCompleted (context + ": remains pending during construction")
                for i in n - 1 .. -1 .. 0 do sources.[i].SetResult(valueOf i)
                scheduler.Drain()
            Expect.isTrue result.IsCompletedSuccessfully (context + ": bounded construction and completion")
            Expect.sequenceEqual (result.GetAwaiter().GetResult()) (expected [0 .. n - 1]) (context + ": complete ordered result")

        let largeCompleted() =
            large "mapT" true List.mapT id id 100000 false
            large "collectT" false List.collectT List.singleton id 500000 false
            large "chooseT" false List.chooseT (fun i -> if i % 2 = 0 then Some i else None) (List.filter (fun i -> i % 2 = 0)) 100000 false
            large "filterT" false List.filterT (fun i -> i % 2 = 0) (List.filter (fun i -> i % 2 = 0)) 100000 false

        let largeDeferred() =
            large "mapT" true List.mapT id id 100000 true
            large "collectT" false List.collectT (fun i -> [i; -i]) (List.collect (fun i -> [i; -i])) 100000 true
            large "chooseT" false List.chooseT (fun i -> if i % 2 = 0 then Some i else None) (List.filter (fun i -> i % 2 = 0)) 100000 true
            large "filterT" false List.filterT (fun i -> i % 2 = 0) (List.filter (fun i -> i % 2 = 0)) 100000 true

    let listTests (target : TestTarget) =
        [
            "Completed and deferred results retain order", Lists.smallResults
            "Terminal states retain shape and scheduling", Lists.terminalStates
            "Synchronous failures retain invocation order", Lists.synchronousFailures
            "Singleton flattening retains task identity",  Lists.singletonIdentity
            "Large completed lists are stack safe",        Lists.largeCompleted
            "Large deferred lists are stack safe",         Lists.largeDeferred
        ]
        |> prepareCasesCpu "Task lists" target

    let tests (target: TestTarget) =
        [
            "Completed antecedent succeeds",              Cases.completedAntecedent
            "Asynchronous antecedent and inner succeed",  Cases.asynchronousAntecedentAndInner
            "Synchronous mapper exception faults result", Cases.synchronousMapperException
            "Null inner task faults result",              Cases.nullInnerTask
            "Antecedent fault propagates",                Cases.antecedentFault
            "Antecedent cancellation propagates",         Cases.antecedentCancellation
            "Inner fault propagates",                     Cases.innerFault
            "Inner cancellation propagates",              Cases.innerCancellation
        ]
        |> prepareCasesCpu "Task.bind" target
