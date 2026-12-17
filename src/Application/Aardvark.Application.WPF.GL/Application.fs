namespace Aardvark.Application.WPF

open Aardvark.Rendering
open Aardvark.Rendering.GL
open Aardvark.Application
open System.Runtime.InteropServices

module Config =
    let mutable useSharingControl = false

type OpenGlApplication(debug : IDebugConfig) =
    do
        Driver.tryForceNvidia()
        OpenTK.Toolkit.Init(OpenTK.ToolkitOptions(Backend = OpenTK.PlatformBackend.PreferNative)) |> ignore

    let runtime = new Runtime(debug)
    let ctx = new Context(runtime, ContextHandleOpenTK.createWithParent debug)

    do runtime.Initialize(ctx)

    new([<Optional; DefaultParameterValue(false)>] debug : bool) = new OpenGlApplication(DebugLevel.ofBool debug)

    member x.Context = ctx
    member x.Runtime = runtime
    
    member x.Dispose() =
        runtime.Dispose()

    member x.Initialize(ctrl : IRenderControl, samples : int) = 
        
        match ctrl with
            | :? RenderControl as ctrl ->
                if Config.useSharingControl then
                    let impl = new OpenGlSharingRenderControl(runtime, samples)
                    ctrl.Implementation <- impl
                else 
                    let impl = new OpenGlRenderControl(runtime, debug, samples) 
                    ctrl.Implementation <- impl
            | _ ->
                failwithf "unknown control type: %A" ctrl
                    
        ()

    interface IApplication with
        member x.Initialize(ctrl : IRenderControl, samples : int) = x.Initialize(ctrl, samples)
        member x.Runtime = x.Runtime :> IRuntime
        member x.Dispose() = x.Dispose()
