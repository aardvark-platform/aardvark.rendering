namespace Aardvark.Rendering.GL

open System
open OpenTK.Graphics.OpenGL4
open Aardvark.Base
open Aardvark.Rendering.GL
open FSharp.Data.Adaptive

[<AllowNullLiteral>]
type Fence private(ctx : ContextHandle, handle : nativeint) =

    static let getCurrentContext() =
        match ContextHandle.Current with
        | ValueSome ctx -> ctx
        | ValueNone -> failf "Cannot use Fence without context"

    static let [<Literal>] GL_TIMEOUT_IGNORED = 0xFFFFFFFFFFFFFFFFUL

    let mutable handle = handle

    member _.Context = ctx

    member this.IsSignaled =
        lock this (fun () ->
            if handle = 0n then
                true
            else
                let status = GL.ClientWaitSync(handle, ClientWaitSyncFlags.None, 0L)
                status = WaitSyncStatus.AlreadySignaled
        )

    static member Create() =
        let ctx = getCurrentContext()

        // enqueue the fence
        let handle = GL.FenceSync(SyncCondition.SyncGpuCommandsComplete, WaitSyncFlags.None)
        GL.Check "could not enqueue fence"
        if handle = 0n then Log.warn "[GL] could not enqueue fence"

        // flush to ensure that the fence will eventually be signaled
        GL.Flush()
        GL.Check "could not flush"

        new Fence(ctx, handle)

    member this.WaitGPU(current : ContextHandle) =
        lock this (fun () ->
            if handle <> 0n then
                if ctx <> current then 
                    GL.WaitSync(handle, WaitSyncFlags.None, GL_TIMEOUT_IGNORED)
                    GL.Check "could not enqueue wait"

            else
                Log.warn "[GL] waiting on disposed fence"
        )

    member this.WaitGPU() =
        let ctx = getCurrentContext()
        this.WaitGPU ctx

    member this.WaitCPU() =
        lock this (fun () ->
            if handle <> 0n then
                match GL.ClientWaitSync(handle, ClientWaitSyncFlags.None, GL_TIMEOUT_IGNORED) with
                | WaitSyncStatus.WaitFailed -> failf "failed to wait for fence"
                | WaitSyncStatus.TimeoutExpired -> failf "fence timeout"
                | _ -> ()
                GL.Check "could not wait for fence"
            else
                Log.warn "[GL] waiting on disposed fence"
        )

    member this.Dispose() =
        lock this (fun () ->
            if handle <> 0n then
                GL.DeleteSync handle
                handle <- 0n
                GL.Check "could not delete fence"
        )

    interface IDisposable with
        member x.Dispose() = x.Dispose()

type FenceSet() =
    let mutable fences = HashMap.empty<ContextHandle, Fence>

    member this.Enqueue() =
        let fence = Fence.Create()
        lock this (fun () ->
            fences <-
                fences |> HashMap.update fence.Context (fun old ->
                    old |> Option.iter _.Dispose()
                    fence
                )
        )

    member this.WaitCPU() =
        let waitFor = 
            lock this (fun () ->
                let res = fences
                fences <- HashMap.empty
                res
            )

        for _, f in waitFor do
            f.WaitCPU()
            f.Dispose()

    member this.WaitGPU() =
        let ctx =
            match ContextHandle.Current with
            | ValueSome ctx -> ctx
            | ValueNone -> failf "Cannot use FenceSet without context"

        lock this (fun () ->
            for _, f in fences do
                f.WaitGPU(ctx)
        )

