namespace Aardvark.Rendering.Tests.Buffer

open System
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Aardvark.SceneGraph
open FSharp.Data.Adaptive
open Expecto

module SingleValue =

    module private Shader =
        open FShade

        type Vertex = { [<Color>] c : V4f }

        let color (v : Vertex) = fragment { return v.c }

    module private Cases =

        [<Struct>]
        type StructWithReference =
            { Number : int
              Text   : string }

        let private structWithReference = { Number = 1; Text = "text" }
        let private structTupleWithReference = struct (1, "text")

        let private checkBuffer (value : obj) =
            let typ = value.GetType()
            let buffer = SingleValueBuffer.create value
            Expect.equal buffer.Value.ContentType typ $"{typ}: content type"
            Expect.isTrue buffer.Value.IsConstant $"{typ}: constant"
            Expect.equal (buffer.Value.GetValueUntyped AdaptiveToken.Top) value $"{typ}: value"

            let view = BufferView buffer
            Expect.isTrue view.IsSingleValue $"{typ}: single value view"
            Expect.equal view.ElementType typ $"{typ}: element type of view"

            buffer

        let createSupported() =
            Expect.isTrue (checkBuffer 42 :? SingleValueBuffer<int>) "int"
            Expect.isTrue (checkBuffer C4b.Red :? SingleValueBuffer<C4b>) "C4b"
            Expect.isTrue (checkBuffer V4f.IOOI :? SingleValueBuffer<V4f>) "V4f"

        let createUnsupported() =
            checkBuffer "text" |> ignore
            checkBuffer [| 1; 2; 3 |] |> ignore
            checkBuffer (System.Version(1, 2)) |> ignore

            // Value types without a corresponding attribute type
            checkBuffer (DateTime(2000, 1, 1)) |> ignore

            // Value types containing references, these violate the unmanaged constraint of
            // SingleValueBuffer but the runtime is expected to only check the struct part.
            checkBuffer structTupleWithReference |> ignore
            checkBuffer structWithReference |> ignore

        let renderUnusedUnsupported (runtime : IRuntime) =
            let color = V4f(0.25f, 0.5f, 0.75f, 1.0f)

            let geometry =
                IndexedGeometry(
                    Mode = IndexedGeometryMode.TriangleStrip,
                    IndexedAttributes = SymDict.ofList [
                        DefaultSemantic.Positions, [| V3f(-1, -1, 0); V3f(1, -1, 0); V3f(-1, 1, 0); V3f(1, 1, 0) |] :> Array
                    ],
                    SingleAttributes = SymDict.ofList [
                        DefaultSemantic.Colors, color :> obj
                        DefaultSemantic.Normals, [| 1; 2; 3 |] :> obj
                        Sym.ofString "Reference", "text" :> obj
                        Sym.ofString "StructWithReference", structWithReference :> obj
                    ]
                )

            use signature =
                runtime.CreateFramebufferSignature([
                    DefaultSemantic.Colors, TextureFormat.Rgba32f
                ])

            use task =
                Sg.ofIndexedGeometry geometry
                |> Sg.effect [ FShade.Effect.ofFunction Shader.color ]
                |> Sg.compile runtime signature

            let output = task |> RenderTask.renderToColor (AVal.constant <| V2i 16)
            output.Acquire()

            try
                let result = output.GetValue().Download().AsPixImage<float32>()
                result |> PixImage.isColor32f Accuracy.low (color.ToArray())
            finally
                output.Release()

    let tests (target : TestTarget) =
        testList "SingleValueBuffer" [
            [
                "Supported types",   Cases.createSupported
                "Unsupported types", Cases.createUnsupported
            ]
            |> prepareCasesCpu "Create" target

            [
                "Unused attributes of unsupported types", Cases.renderUnusedUnsupported
            ]
            |> prepareCasesGpu "Render" target
        ]
