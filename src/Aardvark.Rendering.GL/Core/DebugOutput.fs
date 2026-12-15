namespace Aardvark.Rendering.GL

open System
open System.Runtime.InteropServices
open OpenTK.Graphics
open OpenTK.Graphics.OpenGL4
open Aardvark.Base
open Aardvark.Rendering.GL

#nowarn "9"

type OpenGLException =
    inherit Exception
    val Error: ErrorCode

    new () =
        OpenGLException("An error occurred.")

    new (message: string) =
        { inherit Exception(message); Error = ErrorCode.NoError }

    new (message: string, innerException: exn) =
        { inherit Exception(message, innerException); Error = ErrorCode.NoError }

    new (error: ErrorCode) =
        OpenGLException(error, null, null)

    new (error: ErrorCode, message: string) =
        OpenGLException(error, message, null)

    new (error: ErrorCode, message: string, innerException: exn) =
        let message = if String.IsNullOrEmpty message then "An error occurred" else message
        { inherit Exception($"{message} (Error: {error})", innerException); Error = error }

[<AutoOpen>]
module Error =

    type GL with
        static member private Check(str, throwOnError) =
            let err = GL.GetError()
            if err <> ErrorCode.NoError then
                let str = $"{str}"
                let msg =
                    if String.IsNullOrEmpty str then "An error occurred"
                    else string (Char.ToUpper str.[0]) + str.Substring(1)

                Report.Error($"[GL] {msg} (Error: {err})")

                if throwOnError then
                    raise <| OpenGLException(err, msg)

        /// Gets the value of the GL error flag and logs it
        /// with the given message string if it is not equal to GL_NO_ERROR.
        /// Throws an exception after logging if DebugConfig.ErrorReporting = ThrowOnError.
        /// Does nothing if DebugConfig.ErrorReporting = Disabled | Ignore.
        static member Check str =
            let mode = GL.CheckErrors

            if mode > ErrorReporting.Ignore then
                let throwOnError = (mode = ErrorReporting.ThrowOnError)
                GL.Check(str, throwOnError)

        /// Gets the value of the GL error flag and throws an exception
        /// with the given message string if it is not equal to GL_NO_ERROR.
        static member Assert str =
            GL.Check(str, true)

[<AutoOpen>]
module private IGraphicsContextDebugExtensions =
    let private suffixes = [""; "EXT"; "KHR"; "NV"; "AMD"]

    type IGraphicsContextInternal with
        member x.TryGetAddress (name : string) =
            suffixes |> List.tryPick (fun s ->
                let ptr = x.GetAddress(name + s)
                if ptr <> 0n then Some ptr
                else None
            )

type DebugMessage =
    { Id        : int
      Type      : DebugType
      Source    : DebugSource
      Severity  : DebugSeverity
      Message   : String
      UserParam : nativeint }

[<AutoOpen>]
module private DebugOutputInternals =
    type GLDebugMessageCallbackDel = delegate of callback : nativeint * userData : nativeint -> unit

    [<Literal>]
    let private maxMessageCount = 4096

    let debugCallback (debugMessages : System.Collections.Generic.Queue<DebugMessage>)
                      (debugSource : DebugSource) (debugType : DebugType) (id : int) (severity : DebugSeverity)
                      (length : int) (message : nativeint) (userParam : nativeint) =
        let message = Marshal.PtrToStringAnsi(message, length)

        lock debugMessages (fun _ ->
            while debugMessages.Count >= maxMessageCount do
                debugMessages.Dequeue() |> ignore

            debugMessages.Enqueue {
                Id        = id
                Type      = debugType
                Source    = debugSource
                Severity  = severity
                Message   = message
                UserParam = userParam
            }
        )

        match severity with
        | DebugSeverity.DebugSeverityNotification ->
            Report.Line(2, "[GL:{0}] {1}", userParam, message)

        | DebugSeverity.DebugSeverityMedium ->
            match debugType with
            | DebugType.DebugTypePerformance -> Report.Line(1, "[GL:{0}] {1}", userParam, message)
            | _ -> Report.Warn("[GL:{0}] {1}", userParam, message)

        | DebugSeverity.DebugSeverityHigh ->
            Report.Error("[GL:{0}] {1}", userParam, message)

        | _ ->
            Report.Line(2, "[GL:{0}] {1}", userParam, message)

[<RequireQualifiedAccess>]
type internal DebugOutputMode =
    | Disabled
    | Enabled of synchronous: bool

type internal DebugOutput private (context: OpenTK.ContextHandle) =
    let mutable mode = DebugOutputMode.Disabled
    let messages = System.Collections.Generic.Queue<DebugMessage>()
    let mutable callback = null

    let maxDebugMessageLength = GL.GetInteger(unbox<GetPName> 0x9143)
    let maxDebugGroupStackDepth = GL.GetInteger(unbox<GetPName> 0x826C)
    let maxLabelLength = GL.GetInteger(unbox<GetPName> 0x82E8)
    let mutable debugGroupStackDepth = 1

    let strlen str =
        if isNull str then 0 else String.length str

    static member TryInitialize() =
        let ctx = GraphicsContext.CurrentContext |> unbox<IGraphicsContextInternal>

        if ExtensionHelpers.isSupported (Version(4, 3)) "GL_KHR_debug" then
            Some <| DebugOutput(ctx.Context)
        else
            None

    member _.Mode = mode
    member inline this.IsEnabled = this.Mode <> DebugOutputMode.Disabled
    member inline this.IsSynchronous = match this.Mode with | DebugOutputMode.Enabled s -> s | _ -> false

    member _.GetErrors() =
        lock messages (fun _ ->
            messages
            |> Seq.choose (fun msg ->
                if msg.Severity = DebugSeverity.DebugSeverityHigh then
                    Some msg.Message
                else
                    None
            )
            |> Seq.toArray
        )

    member _.GetMessages() =
        lock messages (fun _ -> messages.ToArray())

    member this.Enable(synchronous: bool, verbosity: DebugOutputSeverity) =
        if not this.IsEnabled then
            GL.Enable(EnableCap.DebugOutput)
            GL.Check "cannot enable debug output"

            callback <- DebugProc (debugCallback messages)
            GL.DebugMessageCallback(callback, context.Handle)
            GL.Check "failed to set debug message callback"

        if synchronous && not <| this.IsSynchronous then
            GL.Enable(EnableCap.DebugOutputSynchronous)
            GL.Check "cannot enable synchronous debug output"

        let severities =
            [
                DebugSeverityControl.DebugSeverityHigh, true
                DebugSeverityControl.DebugSeverityMedium, (verbosity <= DebugOutputSeverity.Medium)
                DebugSeverityControl.DebugSeverityLow, (verbosity <= DebugOutputSeverity.Low)
                DebugSeverityControl.DebugSeverityNotification, (verbosity <= DebugOutputSeverity.Notification)
            ]

        for severity, enabled in severities do
            GL.DebugMessageControl(DebugSourceControl.DontCare, DebugTypeControl.DontCare, severity, 0, (null: uint32[]), enabled)
            GL.Check "failed to set debug message control"

        mode <- DebugOutputMode.Enabled synchronous

    member this.Disable() =
        if this.IsEnabled then
            GL.Disable(EnableCap.DebugOutput)
            GL.Check "cannot disable debug output"
            callback <- null

            if this.IsSynchronous then
                GL.Disable(EnableCap.DebugOutputSynchronous)
                GL.Check "cannot disable synchronous debug output"

        mode <- DebugOutputMode.Disabled

    member _.Print(typ: DebugType, severity: DebugSeverity, id: int, message: string) =
        let length = message |> strlen |> min (maxDebugMessageLength - 1)
        GL.DebugMessageInsert(DebugSourceExternal.DebugSourceApplication, typ, id, severity, length, message)
        GL.Check "cannot insert debug message"

    member _.PushGroup(message: string) =
        if debugGroupStackDepth < maxDebugGroupStackDepth - 1 then
            let length = message |> strlen |> min (maxDebugMessageLength - 1)
            GL.PushDebugGroup(DebugSourceExternal.DebugSourceApplication, 0, length, message)
            GL.Check "cannot push debug group"

        &debugGroupStackDepth += 1

    member _.PopGroup() =
        if debugGroupStackDepth > 1 then
            if debugGroupStackDepth < maxDebugGroupStackDepth - 1 then
                GL.PopDebugGroup()
                GL.Check "cannot pop debug group"

            &debugGroupStackDepth -= 1
        else
            Log.warn $"Cannot pop debug group (stack depth is {debugGroupStackDepth})"

    member _.SetObjectLabel(id: ObjectLabelIdentifier, name: int, label: string) =
        let length = label |> strlen |> min (maxLabelLength - 1)
        GL.ObjectLabel(id, name, length, label)
        GL.Check "cannot set object label"

    member _.GetObjectLabel(id: ObjectLabelIdentifier, name: int) =
        let mutable length = 0
        let mutable result = String.Empty

        use pLength = fixed &length
        GL.GetObjectLabel(id, name, maxLabelLength - 1, pLength, &result)
        GL.Check "cannot get object label length"

        if length > 0 then result.Substring(0, length)
        else null