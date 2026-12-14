namespace Aardvark.Rendering.Tests.Other

open System
open Aardvark.Base
open Aardvark.Rendering.Text
open Aardvark.Rendering.Tests
open Expecto

module ShapeListInsertion =

    module private Cases =

        let private operations = ["add", true, ShapeList.add; "prepend", false, ShapeList.prepend]
        let private frames =
            [ "vertical", ShapeList.translate (V2d(0.0, 10.0))
              "scaled", ShapeList.scale (V2d(2.0, 0.5))
              "combined", (ShapeList.translate (V2d(-3.0, 4.0)) >> ShapeList.scale (V2d(1.5, 2.25)) >> ShapeList.translate (V2d(7.0, -9.0))) ]
        let private controls = ["identity", id; "horizontal", ShapeList.translate (V2d(8.0, 0.0))]
        let private styles = [RenderStyle.Normal; RenderStyle.NoBoundary; RenderStyle.Billboard]

        let private rectangle i =
            let shape = ConcreteShape.fillRectangle (C4b(byte (17+i), byte (83+i), byte (149+i), 201uy)) (Box2d(0.0, 0.0, 2.0, 3.0))
            { shape with
                z = i * 11 - 8
                trafo = M33d.Translation(float i * 6.0 - 2.0, float i - 1.5) * M33d.Rotation(float (i+1) * 0.17) * M33d.Scale(1.25, 0.75) }

        let private points (shape : ConcreteShape) =
            let b = shape.shape.Path.Bounds
            [| V2d(b.Min.X, b.Min.Y); V2d(b.Max.X, b.Min.Y); V2d(b.Max.X, b.Max.Y); V2d(b.Min.X, b.Max.Y) |]
            |> Array.map (fun p ->
                V3d(shape.trafo.M00 * p.X + shape.trafo.M01 * p.Y + shape.trafo.M02,
                    shape.trafo.M10 * p.X + shape.trafo.M11 * p.Y + shape.trafo.M12, 0.0))

        let private world (list : ShapeList) shape =
            points shape |> Array.map list.renderTrafo.Forward.TransformPos

        let private near context expected actual =
            let tolerance = 1e-10 + 1e-11 * max (abs expected) (abs actual)
            Expect.isTrue (Double.IsFinite actual && abs (expected-actual) <= tolerance)
                $"{context}: expected {expected}, got {actual}"

        let private checkBox context (expected : Box2d) (actual : Box2d) =
            near (context + ": min X") expected.Min.X actual.Min.X
            near (context + ": min Y") expected.Min.Y actual.Min.Y
            near (context + ": max X") expected.Max.X actual.Max.X
            near (context + ": max Y") expected.Max.Y actual.Max.Y

        let private metadata (list : ShapeList) =
            list.bounds, list.textBounds, list.zRange, list.renderTrafo, list.renderStyle, list.flipViewDependent

        let private values (list : ShapeList) =
            list.concreteShapes |> List.map (fun s -> s.trafo, s.color, s.z, s.shape, s.shape.Path.Bounds)

        let private checkInsertion name isAdd insert (source : ShapeList) (incoming : ConcreteShape) context =
            let context = $"operation={name}, {context}"
            let beforeMetadata, beforeValues = metadata source, values source
            let beforeIncoming = incoming.trafo, incoming.color, incoming.z, incoming.shape.Path.Bounds
            let retained = source.concreteShapes |> List.map (fun s -> s, world source s)
            let insertedZ = if isAdd then source.zRange.Max + 1 else source.zRange.Min - 1
            let expected = ({ incoming with z = insertedZ }, points incoming) :: retained
            let result = insert incoming source
            let bounds = Box.Union(source.bounds, incoming.bounds)
            checkBox (context + ": result bounds") bounds result.bounds
            checkBox (context + ": text bounds reset to union") bounds result.textBounds
            let geometryBounds = expected |> Seq.collect (snd >> Seq.map (fun (p : V3d) -> p.XY)) |> Box2d
            checkBox (context + ": world geometry agrees with bounds") geometryBounds result.bounds
            let range = if isAdd then Range1i(source.zRange.Min, insertedZ) else Range1i(insertedZ, source.zRange.Max)
            Expect.equal result.zRange range (context + ": z-range policy")
            Expect.equal (result.renderStyle, result.flipViewDependent) (source.renderStyle, source.flipViewDependent) (context + ": list metadata")
            Expect.equal result.renderTrafo (Trafo3d.Translation(bounds.Center.X, 0.0, 0.0)) (context + ": recentered frame")
            Expect.equal result.concreteShapes.Length expected.Length (context + ": shape count")
            List.iteri2 (fun i ((original : ConcreteShape), (vertices : V3d[])) (actual : ConcreteShape) ->
                let context = $"{context}, shape index={i}, original z={original.z}"
                Expect.isTrue (obj.ReferenceEquals(actual.shape, original.shape)) (context + ": shape identity and order")
                Expect.equal (actual.color, actual.z) (original.color, original.z) (context + ": color and z")
                Array.iteri (fun j (p : V3d) ->
                    let q = vertices.[j]
                    near $"{context}, corner={j}, X" q.X p.X
                    near $"{context}, corner={j}, Y" q.Y p.Y
                    near $"{context}, corner={j}, Z" q.Z p.Z
                ) (world result actual)
            ) expected result.concreteShapes
            Expect.equal (metadata source) beforeMetadata (context + ": immutable source metadata")
            Expect.equal (values source) beforeValues (context + ": immutable source shapes")
            Expect.equal (incoming.trafo, incoming.color, incoming.z, incoming.shape.Path.Bounds) beforeIncoming (context + ": immutable incoming shape")
            result

        let private input count transform style flip =
            let source = [for i in 0 .. count-1 -> rectangle i] |> ShapeList.ofList |> transform
            { source with textBounds = source.bounds.EnlargedBy(3.0); renderStyle = style; flipViewDependent = flip }

        let private collect (failures : ResizeArray<string>) context action =
            try action() with error -> failures.Add(context + ": " + error.Message)

        let private checkFrames frames =
            let failures = ResizeArray<string>()
            for name, isAdd, insert in operations do
                for frame, transform in frames do
                    for count in [1; 3] do
                        for style in styles do
                            for flip in [false; true] do
                                let context = $"frame={frame}, count={count}, style={style}, flip={flip}"
                                collect failures $"operation={name}, {context}" (fun () ->
                                    let source = input count transform style flip
                                    checkInsertion name isAdd insert source (rectangle 7) context |> ignore)
            Expect.isEmpty failures (String.concat "\n" failures)

        let transformed() = checkFrames frames
        let controlsUnchanged() = checkFrames controls

        let repeated() =
            let failures = ResizeArray<string>()
            for name, isAdd, insert in operations do
                for frame, transform in frames do
                    for style in styles do
                        for flip in [false; true] do
                            let context = $"operation={name}, frame={frame}, style={style}, flip={flip}"
                            collect failures context (fun () ->
                                let mutable source = input 3 transform style flip
                                for step in 0 .. 3 do
                                    source <- checkInsertion name isAdd insert source (rectangle (step+8)) $"{context}, step={step}"
                                    let moved = source |> ShapeList.scale (V2d(0.75, 1.5)) |> ShapeList.translate (V2d(-2.0, 3.0))
                                    source <- { moved with renderStyle = style; flipViewDependent = flip })
            Expect.isEmpty failures (String.concat "\n" failures)

    let tests (target : TestTarget) =
        [
            "Retained and inserted world geometry", Cases.transformed
            "Repeated insertion preserves geometry", Cases.repeated
            "Identity and horizontal frame controls", Cases.controlsUnchanged
        ]
        |> prepareCasesCpu "ShapeList.Insertion" target
