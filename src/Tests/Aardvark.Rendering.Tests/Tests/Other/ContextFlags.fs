namespace Aardvark.Rendering.Tests.Other

open Aardvark.Rendering
open Aardvark.Rendering.GL
open Aardvark.Rendering.Tests
open Expecto
open OpenTK.Graphics.OpenGL4

module ContextFlags =

    module Cases =

        let private resetNotificationStrategy = unbox<GetPName> 0x8256 // GL_RESET_NOTIFICATION_STRATEGY
        let private loseContextOnReset = 0x8252                         // GL_LOSE_CONTEXT_ON_RESET
        let private noErrorBit = 0x8                                    // GL_CONTEXT_FLAG_NO_ERROR_BIT

        /// The context flags and reset notification strategy of a GLFW context created with error checks disabled.
        let private read (allowNoError : bool) =
            let allowed = RuntimeConfig.AllowNoErrorContext
            RuntimeConfig.AllowNoErrorContext <- allowNoError

            try
                use app = TestApplication.create' DebugLevel.None (TestBackend.GL Framework.GLFW)
                let ctx = (unbox<Runtime> app.Runtime).Context

                let result =
                    use __ = ctx.ResourceLock
                    let flags = GL.GetInteger(GetPName.ContextFlags)
                    let strategy = GL.GetInteger resetNotificationStrategy
                    let noErrorSupported = ctx.Driver.extensions |> Set.contains "GL_KHR_no_error"
                    flags, strategy, noErrorSupported

                app.Complete()
                result

            finally
                RuntimeConfig.AllowNoErrorContext <- allowed

        let noErrorByDefault() =
            let flags, strategy, noErrorSupported = read true
            Expect.equal strategy loseContextOnReset "Reset notification strategy"
            Expect.equal (flags &&& noErrorBit <> 0) noErrorSupported $"No-error flag (context flags 0x%X{flags})"

        let robustWithoutNoError() =
            let flags, strategy, _ = read false
            Expect.equal strategy loseContextOnReset "Reset notification strategy"
            Expect.equal (flags &&& noErrorBit) 0 $"No-error flag (context flags 0x%X{flags})"

    // Each case creates the application it reads, with error checks disabled: prepareCasesFor would create one with
    // the tests' debug configuration around it, and disposing either terminates GLFW for both.
    let tests (target : TestTarget) =
        testList "Context flags" [
            if target = TestTarget.GLFW then
                testCase "No-error context with checks disabled" Cases.noErrorByDefault     |> testSequenced
                testCase "Robust context without no-error"       Cases.robustWithoutNoError |> testSequenced
        ]
