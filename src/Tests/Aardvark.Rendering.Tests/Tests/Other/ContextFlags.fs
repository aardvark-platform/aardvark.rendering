namespace Aardvark.Rendering.Tests.Other

open Aardvark.Rendering.GL
open Aardvark.Rendering.Tests
open Expecto
open OpenTK.Graphics.OpenGL4

module ContextFlags =

    module Cases =

        /// The context flags and reset notification strategy of a GLFW context created with the given debug
        /// configuration, and whether the driver supports no-error and robust contexts.
        let private read (debug : DebugConfig) =
            use app = TestApplication.create' debug (TestBackend.GL Framework.GLFW)
            let ctx = (unbox<Runtime> app.Runtime).Context

            let result =
                use __ = ctx.ResourceLock
                let flags = GL.GetInteger(GetPName.ContextFlags)
                let strategy = GL.GetInteger(GetPName.ResetNotificationStrategy)
                // GLFW only applies the no-error and robustness hints where the platform has one of the
                // corresponding context creation extensions. The extension query needs a current context,
                // which the resource lock provides.
                let platformSupports (extensions : string list) =
                    let glfw = Silk.NET.GLFW.Glfw.GetApi()
                    extensions |> List.exists glfw.ExtensionSupported

                let noErrorSupported =
                    ctx.Driver.extensions |> Set.contains "GL_KHR_no_error" &&
                    platformSupports [ "WGL_ARB_create_context_no_error"
                                       "GLX_ARB_create_context_no_error"
                                       "EGL_KHR_create_context_no_error" ]

                let robustnessSupported =
                    platformSupports [ "WGL_ARB_create_context_robustness"
                                       "GLX_ARB_create_context_robustness"
                                       "EGL_EXT_create_context_robustness" ]
                flags, strategy, noErrorSupported, robustnessSupported

            app.Complete()
            result

        let private hasFlag (bit : All) (flags : int) =
            flags &&& int bit <> 0

        // With errors disabled and nothing that excludes it, the context is a no-error context where supported.
        let noErrorWhenDisabled() =
            let flags, strategy, noErrorSupported, _ = read DebugConfig.None
            Expect.equal (hasFlag All.ContextFlagNoErrorBit flags) noErrorSupported $"No-error flag (context flags 0x%X{flags})"
            Expect.isFalse (hasFlag All.ContextFlagRobustAccessBit flags) $"Robust access flag (context flags 0x%X{flags})"
            Expect.equal strategy (int All.NoResetNotification) "Reset notification strategy"

        // A robust context cannot be a no-error context.
        let robustWithoutNoError() =
            let flags, strategy, _, robustnessSupported = read { DebugConfig.None with Robustness = true }
            Expect.isFalse (hasFlag All.ContextFlagNoErrorBit flags) $"No-error flag (context flags 0x%X{flags})"
            Expect.equal (hasFlag All.ContextFlagRobustAccessBit flags) robustnessSupported $"Robust access flag (context flags 0x%X{flags}, reset strategy 0x%X{strategy})"

            if robustnessSupported then
                Expect.equal strategy (int All.LoseContextOnReset) "Reset notification strategy"

        // A debug context cannot be a no-error context.
        let debugWithoutNoError() =
            let flags, _, _, _ = read { DebugConfig.None with DebugOutput = Some DebugOutputConfig.Minimal }
            Expect.isFalse (hasFlag All.ContextFlagNoErrorBit flags) $"No-error flag (context flags 0x%X{flags})"

        // Errors that are only ignored are still generated, so the context is not a no-error context.
        let ignoreWithoutNoError() =
            let flags, _, _, _ = read { DebugConfig.None with ErrorReporting = ErrorReporting.Ignore }
            Expect.isFalse (hasFlag All.ContextFlagNoErrorBit flags) $"No-error flag (context flags 0x%X{flags})"

    // Each case creates the application it reads, with its own debug configuration: prepareCasesFor would create one
    // with the tests' debug configuration around it, and disposing either terminates GLFW for both.
    let tests (target : TestTarget) =
        testList "Context flags" [
            if target = TestTarget.GLFW then
                testCase "No-error context with errors disabled"   Cases.noErrorWhenDisabled  |> testSequenced
                testCase "Robust context without no-error"         Cases.robustWithoutNoError |> testSequenced
                testCase "Debug context without no-error"          Cases.debugWithoutNoError  |> testSequenced
                testCase "No no-error context with errors ignored" Cases.ignoreWithoutNoError |> testSequenced
        ]
