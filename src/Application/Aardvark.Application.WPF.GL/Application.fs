namespace Aardvark.Application.WPF

open Aardvark.Rendering
open Aardvark.Rendering.GL
open Aardvark.Application
open System.Runtime.InteropServices

/// How WPF render controls display the rendered image.
type RenderControlKind =
    /// Hosts a Windows Forms control. WPF content cannot be drawn on top of it.
    | WindowsForms = 0
    /// Draws into a WPF image shared with Direct3D. Requires WGL_NV_DX_interop.
    | Sharing = 1

type OpenGlApplication(debug : IDebugConfig,
                       [<Optional; DefaultParameterValue(RenderControlKind.WindowsForms)>] controlKind : RenderControlKind) =
    do
        Driver.tryForceNvidia()
        OpenTK.Toolkit.Init(OpenTK.ToolkitOptions(Backend = OpenTK.PlatformBackend.PreferNative)) |> ignore

    let runtime = new Runtime(debug)
    let ctx = new Context(runtime, ContextHandleOpenTK.createWithParent debug)

    do runtime.Initialize(ctx)

    new([<Optional; DefaultParameterValue(false)>] debug : bool,
        [<Optional; DefaultParameterValue(RenderControlKind.WindowsForms)>] controlKind : RenderControlKind) =
        new OpenGlApplication(DebugLevel.ofBool debug, controlKind)

    member x.Context = ctx
    member x.Runtime = runtime

    member x.Dispose() =
        runtime.Dispose()

    member x.Initialize(ctrl : IRenderControl, samples : int) =
        match ctrl with
        | :? RenderControl as ctrl ->
            match controlKind with
            | RenderControlKind.Sharing ->
                ctrl.Implementation <- new OpenGlSharingRenderControl(runtime, samples)
            | _ ->
                ctrl.Implementation <- new OpenGlRenderControl(runtime, debug, samples)
        | _ ->
            failwithf "unknown control type: %A" ctrl

    interface IApplication with
        member x.Initialize(ctrl : IRenderControl, samples : int) = x.Initialize(ctrl, samples)
        member x.Runtime = x.Runtime :> IRuntime
        member x.Dispose() = x.Dispose()
