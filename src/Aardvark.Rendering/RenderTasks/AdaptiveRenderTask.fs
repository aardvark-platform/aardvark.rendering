namespace Aardvark.Rendering

open FSharp.Data.Adaptive

type AdaptiveRenderTask(input : aval<IRenderTask>) =
    inherit AbstractRenderTask()
    let mutable inner : Option<IRenderTask> = None

    let updateInner (token : AdaptiveToken) (renderToken : RenderToken) =
        let next = input.GetValue(token, renderToken)
        let retired =
            match inner with
            | Some current when current = next -> None
            | previous ->
                match token.Caller with
                | Some caller -> next.Outputs.Add caller |> ignore
                | None -> ()
                previous

        // Keep ownership of the replacement even if retiring the old task fails.
        inner <- Some next
        retired |> Option.iter (fun task -> task.Dispose())
        next

    override x.Use(f : unit -> 'a) =
        lock x (fun () ->
            lock input (fun () ->
                input.GetValue().Use f
            )
        )

    override x.FramebufferSignature =
        let v = input.GetValue (AdaptiveToken.Top.WithCaller x)
        v.FramebufferSignature

    override x.PerformUpdate(token, renderToken) =
        let ni = updateInner token renderToken
        ni.Update(token, renderToken)

    override x.Perform(token, renderToken, fbo) =
        let ni = updateInner token renderToken
        ni.Run(token, renderToken, fbo)

    override x.Release() =
        input.Outputs.Remove x |> ignore
        match inner with
        | Some i ->
            i.Dispose()
            inner <- None
        | _ -> ()

    override x.Runtime = input.GetValue(AdaptiveToken.Top.WithCaller x).Runtime