namespace Aardvark.Rendering.Tests.Texture

open System
open System.Runtime.CompilerServices
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open FSharp.Data.Adaptive
open Expecto

module AdaptiveRenderbufferNaming =

    module private Cases =

        [<MethodImpl(MethodImplOptions.NoInlining)>]
        let private throwNaming (error : exn) : unit = raise error

        type private Renderbuffer(runtime : ITextureRuntime, id : int, size, format, samples,
                                  onName : unit -> unit, cleanupThrows) =
            let mutable name = null
            let mutable disposals = 0
            let mutable disposed = false

            member val Names = ResizeArray<string>()
            member _.Disposals = disposals
            member _.Disposed = disposed

            interface IRenderbuffer with
                member _.Runtime = runtime
                member _.Handle = uint64 id
                member _.Size = size
                member _.Format = format
                member _.Samples = samples
                member this.Name
                    with get() = name
                    and set value =
                        this.Names.Add value
                        onName()
                        name <- value
                member _.Dispose() =
                    disposals <- disposals + 1
                    if cleanupThrows then failwith "cleanup"
                    disposed <- true

        let private unexpected() = failwith "Unexpected runtime operation"

        type private Runtime() =
            member val Buffers = ResizeArray<Renderbuffer>()
            member val NamingError : exn option = None with get, set
            member val CleanupThrows = false with get, set

            interface ITextureRuntime with
                member this.CreateRenderbuffer(size, format, samples) =
                    let onName() = this.NamingError |> Option.iter throwNaming
                    let rb = new Renderbuffer(this, this.Buffers.Count + 1, size, format, samples, onName, this.CleanupThrows)
                    this.Buffers.Add rb
                    rb :> IRenderbuffer
                member _.CreateTexture(_, _, _, _, _) = unexpected()
                member _.CreateTextureArray(_, _, _, _, _, _) = unexpected()
                member _.PrepareTexture _ = unexpected()
                member _.Copy(_, _, _, _, _, _, _, _) = unexpected()
                member _.Blit(_, _, _, _) = unexpected()
                member _.CreateStreamingTexture _ = unexpected()
                member _.CreateSparseTexture<'T when 'T : unmanaged>(_, _, _, _, _, _, _) : ISparseTexture<'T> = unexpected()
                member _.GenerateMipMaps _ = unexpected()
                member _.Download(_, _, _, _, _) = unexpected()
                member _.Upload(_, _, _, _, _) = unexpected()
                member _.DownloadStencil(_, _, _, _, _) = unexpected()
                member _.DownloadDepth(_, _, _, _, _) = unexpected()
                member _.Clear(_, _) = unexpected()
                member _.CreateTextureView(_, _, _, _) = unexpected()

            interface IBufferRuntime with
                member _.PrepareBuffer(_, _, _) = unexpected()
                member _.CreateBuffer(_, _, _) = unexpected()
                member _.Upload(_, _, _, _, _) = unexpected()
                member _.Download(_, _, _, _) = unexpected()
                member _.DownloadAsync(_, _, _, _) = unexpected()
                member _.Copy(_, _, _, _, _, _) = unexpected()

        type private Fixture(adaptiveSamples : bool) =
            let runtime = Runtime()
            let size = cval (V2i(8, 6))
            let samples = cval 2
            let token = RenderToken.Zero
            let resource =
                let rt = runtime :> ITextureRuntime
                if adaptiveSamples then rt.CreateRenderbuffer(size, TextureFormat.Rgba8, samples)
                else rt.CreateRenderbuffer(size, TextureFormat.Rgba8, samples.Value)
            do resource.Acquire()

            member _.Runtime = runtime
            member _.Resource = resource
            member _.Counts = token.TotalCreatedResources, token.TotalReplacedResources
            member _.Get() = (resource :> IAdaptiveResource<IRenderbuffer>).GetValue(AdaptiveToken.Top, token)
            member _.Change() =
                transact (fun () ->
                    if adaptiveSamples then samples.Value <- 4
                    else size.Value <- V2i(16, 6))

            interface IDisposable with
                member _.Dispose() = resource.ReleaseAll()

        let private expectFailure context (runtime : Runtime) action =
            let error = InvalidOperationException("naming")
            runtime.NamingError <- Some error
            let actual =
                try action(); None
                with e -> Some e
            runtime.NamingError <- None
            match actual with
            | None -> failtestf "%s: expected naming failure" context
            | Some e ->
                Expect.isTrue (obj.ReferenceEquals(e, error)) $"{context}: wrong exception: {e}"
                Expect.stringContains e.StackTrace "throwNaming" $"{context}: original naming stack"

        let private checkFailure retry adaptive replacement cleanupThrows name =
            let context = $"adaptive={adaptive}, replacement={replacement}, cleanupThrows={cleanupThrows}, named={not (isNull name)}"
            use f = new Fixture(adaptive)
            let buffers = f.Runtime.Buffers
            f.Resource.Name <- name
            if replacement then
                f.Get() |> ignore
                f.Change()

            // Check the fresh allocations independently of the predecessor's retirement policy.
            let first = if replacement then 1 else 0
            f.Runtime.CleanupThrows <- cleanupThrows
            for attempt in 1 .. 2 do
                let context = $"{context}, attempt={attempt}"
                expectFailure context f.Runtime (fun () -> f.Get() |> ignore)
                Expect.equal buffers.Count (first + attempt) $"{context}: fresh allocation"
                let failed = buffers.[first + attempt - 1]
                Expect.equal failed.Disposals 1 $"{context}: unpublished handle cleanup attempts"
                Expect.equal failed.Disposed (not cleanupThrows) $"{context}: cleanup completed"
                Expect.isTrue f.Resource.OutOfDate $"{context}: retry possible"
                if attempt = 1 then
                    let counts = if replacement then (1, 1) else (1, 0)
                    Expect.equal f.Counts counts $"{context}: creation and replacement statistics"

            if retry then
                f.Runtime.CleanupThrows <- false
                let current = f.Get()
                Expect.equal buffers.Count (first + 3) $"{context}: retry allocated"
                Expect.isTrue (obj.ReferenceEquals(current, buffers.[first + 2])) $"{context}: published fresh handle"
                Expect.equal current.Name name $"{context}: retry preserved name"
                Expect.isTrue (obj.ReferenceEquals(current, f.Get())) $"{context}: successful retry cached"
                Expect.equal buffers.[first + 2].Disposals 0 $"{context}: live until release"

            let count = buffers.Count
            f.Resource.Release()
            f.Resource.ReleaseAll()
            Expect.equal buffers.Count count $"{context}: release did not allocate"
            for i in first .. count - 1 do
                let rb = buffers.[i]
                Expect.equal (Seq.toList rb.Names) [name] $"{context}, index={i}: named once"
                Expect.equal rb.Disposals 1 $"{context}, index={i}: exactly one cleanup attempt"

        let private failedNaming retry =
            for adaptive in [false; true] do
                for replacement in [false; true] do
                    for cleanupThrows in [false; true] do
                        for name in [null; "color"] do
                            checkFailure retry adaptive replacement cleanupThrows name

        let retryAfterFailure() = failedNaming true
        let releaseAfterFailure() = failedNaming false

        let liveRename() =
            for adaptive in [false; true] do
                let context = $"adaptive={adaptive}"
                use f = new Fixture(adaptive)
                f.Resource.Name <- "initial"
                let current = f.Get()
                let rb = f.Runtime.Buffers.[0]
                expectFailure context f.Runtime (fun () -> f.Resource.Name <- "failed")
                Expect.equal (f.Resource.Name, current.Name) ("failed", "initial") $"{context}: requested and live names"
                Expect.isTrue (obj.ReferenceEquals(current, f.Get())) $"{context}: published handle retained"
                Expect.equal rb.Disposals 0 $"{context}: no cleanup on live rename"
                f.Resource.Name <- "recovered"
                Expect.equal current.Name "recovered" $"{context}: rename after failure"
                Expect.equal f.Counts (1, 0) $"{context}: no replacement"
                f.Resource.Release()
                Expect.equal rb.Disposals 1 $"{context}: released once"

    let tests (target : TestTarget) =
        [
            "Retry after failed naming",    Cases.retryAfterFailure
            "Release after failed naming",  Cases.releaseAfterFailure
            "Failed live rename",           Cases.liveRename
        ]
        |> prepareCasesCpu "Adaptive renderbuffer naming" target
