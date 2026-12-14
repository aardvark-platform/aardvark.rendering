namespace Aardvark.Rendering.Tests.Other

open System
open Aardvark.Base
open Aardvark.Rendering.Text
open Aardvark.Rendering.Tests
open Expecto

module ConcreteShapeTransforms =

    module private Cases =

        let private color = C4b(17uy, 83uy, 149uy, 201uy)
        let private boxes = [Box2d(0.0, 0.0, 2.0, 3.0); Box2d(-2.5, 1.25, 4.0, 5.75)]
        let private matrices =
            [ "identity", M33d.Identity
              "scale", M33d.Scale(2.0, 0.5)
              "rotation", M33d.Rotation(0.37)
              "translation", M33d.Translation(10.0, 20.0)
              "negative translation", M33d.Translation(-8.0, 3.5)
              "translated scale", M33d.Translation(10.0, 20.0) * M33d.Scale(2.0, 0.5)
              "translated rotation", M33d.Translation(-8.0, 3.5) * M33d.Rotation(0.37)
              "translated rotated scale", M33d.Translation(10.0, -20.0) * M33d.Rotation(-0.7) * M33d.Scale(0.5, 3.0) ]

        let private embed (m : M33d) offPlane =
            M44d(m.M00, m.M01, (if offPlane then 11.0 else 0.0), m.M02,
                 m.M10, m.M11, (if offPlane then -13.0 else 0.0), m.M12,
                 (if offPlane then 7.0 else 0.0), (if offPlane then 9.0 else 0.0), (if offPlane then -2.25 else 1.0), (if offPlane then -21.0 else 0.0),
                 m.M20, m.M21, (if offPlane then 17.0 else 0.0), m.M22)

        let private rounded (m : M33d) = M33d.op_Explicit (M33f m)

        let private near expected actual context =
            Expect.isTrue (Double.IsFinite actual && abs (expected - actual) <= 1e-10 * max 1.0 (max (abs expected) (abs actual)))
                $"{context}: expected {expected}, got {actual}"

        let private boundsNear (expected : Box2d) (actual : Box2d) context =
            near expected.Min.X actual.Min.X (context + ": min X")
            near expected.Min.Y actual.Min.Y (context + ": min Y")
            near expected.Max.X actual.Max.X (context + ": max X")
            near expected.Max.Y actual.Max.Y (context + ": max Y")

        let private affineBounds (m : M33d) (box : Box2d) =
            let mutable result = Box2d.Invalid
            for x in [box.Min.X; box.Max.X] do
                for y in [box.Min.Y; box.Max.Y] do
                    result.ExtendBy(V2d(m.M00 * x + m.M01 * y + m.M02, m.M10 * x + m.M11 * y + m.M12))
            result

        let private check (source : ConcreteShape) beforeBounds (expected : M33d) (actual : ConcreteShape) context =
            Expect.equal actual.trafo expected (context + ": matrix and composition order")
            boundsNear (affineBounds expected source.shape.Path.Bounds) actual.bounds context
            Expect.isTrue (obj.ReferenceEquals(actual.shape, source.shape)) (context + ": shape identity")
            Expect.equal (actual.color, actual.z) (source.color, source.z) (context + ": color and z")
            boundsNear beforeBounds source.bounds (context + ": immutable source bounds")

        let private collect (failures : ResizeArray<string>) context action =
            try action() with error -> failures.Add(context + ": " + error.Message)

        let equivalentBounds() =
            let failures = ResizeArray<string>()
            for box in boxes do
                let source = ConcreteShape.fillRectangle color box
                for name, matrix in matrices do
                    let m44 = embed matrix false
                    let m44f = M44f m44
                    let values =
                        [ "M44d", matrix, ConcreteShape.transform m44 source
                          "M44f", rounded matrix, ConcreteShape.transform m44f source ]
                    for precision, expected, actual in values do
                        let context = $"box={box}, transform={name}, precision={precision}"
                        collect failures context (fun () ->
                            let reference = ConcreteShape.transform expected source
                            Expect.equal actual.trafo reference.trafo (context + ": equivalent 2D transform")
                            check source box expected actual context
                            Expect.equal source.trafo M33d.Identity (context + ": original transform"))
            Expect.isEmpty failures (String.concat "\n" failures)

        let compositionAndOwnership() =
            let failures = ResizeArray<string>()
            let initial = M33d.Translation(-3.0, 4.0) * M33d.Rotation(-0.2) * M33d.Scale(1.25, 2.0)
            for box in boxes do
                for z in [-17; 0; 23] do
                    let rectangle = ConcreteShape.fillRectangle color box
                    let seed = { rectangle with z = z }
                    let source = ConcreteShape.transform initial seed
                    let before = source.bounds
                    for name, matrix in matrices do
                        let m44 = embed matrix false
                        let values =
                            [ "M44d", matrix, ConcreteShape.transform m44 source
                              "M44f", rounded matrix, ConcreteShape.transform (M44f m44) source ]
                        for precision, converted, actual in values do
                            let context = $"box={box}, z={z}, transform={name}, precision={precision}"
                            collect failures context (fun () ->
                                check source before (converted * initial) actual context
                                Expect.equal source.trafo initial (context + ": immutable original transform")
                                Expect.equal seed.trafo M33d.Identity (context + ": immutable seed transform")
                                Expect.equal (source.color, source.z) (color, z) (context + ": immutable original metadata"))
            Expect.isEmpty failures (String.concat "\n" failures)

        let planeProjection() =
            let failures = ResizeArray<string>()
            let matrices = [M33d.Identity; M33d.Translation(10.0, 20.0); M33d(2.0, -0.25, 10.0, 0.5, 3.0, 20.0, 0.125, -0.0625, 1.5)]
            for matrix in matrices do
                for offPlane in [false; true] do
                    let m44 = embed matrix offPlane
                    let values =
                        [ "M44d", matrix, ConcreteShape.TrafoConverter.ToM33d m44
                          "M44f", rounded matrix, ConcreteShape.TrafoConverter.ToM33d (M44f m44) ]
                    for precision, expected, actual in values do
                        let context = $"matrix={matrix}, off-plane coefficients={offPlane}, precision={precision}"
                        collect failures context (fun () -> Expect.equal actual expected (context + ": X Y W rows and columns on z=0"))
            Expect.isEmpty failures (String.concat "\n" failures)

        let otherOverloads() =
            let rectangle = ConcreteShape.fillRectangle color boxes.Head
            let source = { rectangle with z = 17 }
            for name, matrix in matrices do
                let floating = rounded matrix
                let trafo = Trafo2d(matrix, matrix.Inverse)
                let values =
                    [ "M33d", matrix, ConcreteShape.transform matrix source
                      "M23d", matrix, ConcreteShape.transform (M23d matrix) source
                      "Trafo2d", matrix, ConcreteShape.transform trafo source
                      "M33f", floating, ConcreteShape.transform (M33f matrix) source
                      "M23f", floating, ConcreteShape.transform (M23f matrix) source ]
                for kind, expected, actual in values do
                    check source boxes.Head expected actual $"transform={name}, overload={kind}"
                    Expect.equal source.trafo M33d.Identity "Other overloads do not mutate the source"

    let tests (target : TestTarget) =
        [
            "Equivalent matrices preserve bounds",       Cases.equivalentBounds
            "Composition preserves source and metadata", Cases.compositionAndOwnership
            "XY plane preserves homogeneous rows",       Cases.planeProjection
            "Other converter overloads retain behavior", Cases.otherOverloads
        ]
        |> prepareCasesCpu "ConcreteShape transforms" target
