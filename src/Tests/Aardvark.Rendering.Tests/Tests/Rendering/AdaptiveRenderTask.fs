namespace Aardvark.Rendering.Tests.Rendering

open System
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open FSharp.Data.Adaptive
open Expecto

module AdaptiveRenderTaskTests =

    module private Cases =

        type private Route = Bind | OfAVal
        type private Call = Update | Run

        // Count every disposal attempt, including retries hidden by AbstractRenderTask.Dispose.
        type private Child() =
            inherit AdaptiveObject()
            let id = RenderTaskId.New()
            member val Calls = 0 with get, set
            member val LastCall : (Call * RenderToken) option = None with get, set
            member val Disposals = 0 with get, set
            member val OnDispose : unit -> unit = ignore with get, set

            member private x.Record(token, rt, call) =
                x.EvaluateAlways token (fun _ ->
                    x.Calls <- x.Calls + 1
                    x.LastCall <- Some (call, rt)
                )

            interface IRenderTask with
                member _.Id = id
                member _.Name with get() = "child" and set _ = ()
                member _.Runtime = None
                member _.FramebufferSignature = None
                member _.FrameId = 0UL
                member _.Use f = f()
                member x.Update(token, rt) = x.Record(token, rt, Update)
                member x.Run(token, rt, _) = x.Record(token, rt, Run)
                member x.Dispose() =
                    x.Disposals <- x.Disposals + 1
                    x.OnDispose()

        let private forEach action =
            for route in [Bind; OfAVal] do
                for call in [Update; Run] do
                    action route call $"{route}, {call}"

        type private Fixture(route, context) =
            let first = new Child()
            let selected = cval (Ok first : Result<Child, exn>)
            let mutable renderToken = RenderToken.Empty
            let resolve (value : Result<Child, exn>) =
                match value with
                | Ok child -> child :> IRenderTask
                | Error error -> raise error

            let input =
                { new AdaptiveResource<IRenderTask>() with
                    override _.Create() = ()
                    override _.Destroy() = ()
                    override _.Compute(token, rt) =
                        Expect.isTrue (obj.ReferenceEquals(renderToken, rt)) $"{context}: input render token"
                        resolve (selected.GetValue token) }

            let task =
                match route with
                | Bind -> RenderTask.bind resolve selected
                | OfAVal ->
                    input.Acquire()
                    RenderTask.ofAVal input

            member _.First = first
            member _.Task = task
            member _.Select value = transact (fun () -> selected.Value <- value)

            member private _.Invoke call =
                renderToken <- RenderToken.Zero
                match call with
                | Update -> task.Update(AdaptiveToken.Top, renderToken)
                | Run -> task.Run(AdaptiveToken.Top, renderToken, Unchecked.defaultof<OutputDescription>)

            member x.Succeed(call, child : Child) =
                let before = child.Calls
                x.Invoke call
                Expect.equal child.Calls (before + 1) $"{context}: {call} count"
                let actual, rt = child.LastCall.Value
                Expect.equal actual call $"{context}: entry point"
                Expect.isTrue (obj.ReferenceEquals(rt, renderToken)) $"{context}: {call} render token"
                Expect.isFalse task.OutOfDate $"{context}: successful {call}"

            member x.Fail(call, expected : exn) =
                let error = try x.Invoke call; None with e -> Some e
                Expect.isTrue (error |> Option.exists (fun e -> obj.ReferenceEquals(e, expected))) $"{context}: expected original error, got {error}"
                Expect.isTrue task.OutOfDate $"{context}: failed call must remain retryable"

            interface IDisposable with
                member _.Dispose() =
                    first.OnDispose <- ignore
                    task.Dispose()
                    if route = OfAVal then input.Release()

        type private Recovery = Dispose | Switch | Retry of Call

        let private failedCleanup recovery =
            forEach (fun route call label ->
                let context = $"{label}, {recovery}"
                use f = new Fixture(route, context)
                let replacement = new Child()
                let error = InvalidOperationException("retiring first child")
                let mutable linked = false
                f.First.OnDispose <- fun () ->
                    linked <- not replacement.Outputs.IsEmpty
                    match recovery with
                    | Retry _ -> () // Cleanup would throw on every retry.
                    | _ -> f.First.OnDispose <- ignore
                    raise error

                f.Succeed(call, f.First)
                f.Select (Ok replacement)
                f.Fail(call, error)
                Expect.equal (f.First.Calls, replacement.Calls, replacement.Disposals) (1, 0, 0) $"{context}: failed switch"

                match recovery with
                | Dispose -> ()
                | Switch ->
                    let last = new Child()
                    f.Select (Ok last)
                    f.Succeed(call, last)
                    Expect.equal replacement.Disposals 1 $"{context}: skipped child retired"
                    f.Task.Dispose()
                    Expect.equal last.Disposals 1 $"{context}: last child released"
                | Retry retry ->
                    f.Succeed(retry, replacement)
                    transact replacement.MarkOutdated
                    Expect.isTrue f.Task.OutOfDate $"{context}: replacement invalidates wrapper"
                    f.Succeed(Update, replacement)

                f.Task.Dispose()
                Expect.equal (f.First.Disposals, replacement.Disposals) (1, 1) $"{context}: each child released once"
                Expect.isTrue linked $"{context}: replacement dependency missing during cleanup"
            )

        let dispose() = failedCleanup Dispose
        let switch() = failedCleanup Switch

        let retry() =
            for call in [Update; Run] do failedCleanup (Retry call)

        let failedSelection() =
            forEach (fun route call context ->
                use f = new Fixture(route, context)
                let error = InvalidOperationException("selecting replacement")
                f.Succeed(call, f.First)
                f.Select (Error error)
                f.Fail(call, error)
                Expect.equal (f.First.Calls, f.First.Disposals) (1, 0) $"{context}: previous child retained"
                f.Task.Dispose()
                Expect.equal f.First.Disposals 1 $"{context}: previous child released"
            )

        let successfulSwitch() =
            forEach (fun route call context ->
                use f = new Fixture(route, context)
                f.Succeed(call, f.First)
                transact f.First.MarkOutdated
                f.Succeed(call, f.First)
                Expect.equal f.First.Disposals 0 $"{context}: same child reused"
                let replacement = new Child()
                f.Select (Ok replacement)
                f.Succeed(call, replacement)
                Expect.equal (f.First.Disposals, replacement.Disposals) (1, 0) $"{context}: previous child retired"
                f.Task.Dispose()
                Expect.equal replacement.Disposals 1 $"{context}: replacement released"
            )

    let tests (target : TestTarget) =
        [
            "Dispose after failed cleanup", Cases.dispose
            "Switch after failed cleanup",  Cases.switch
            "Retry after failed cleanup",   Cases.retry
            "Selection failure",            Cases.failedSelection
            "Successful reuse and switch",  Cases.successfulSwitch
        ]
        |> prepareCasesCpu "Adaptive render tasks" target
