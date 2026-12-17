namespace Aardvark.Rendering.Tests.IndexedGeometry

open System
open System.Reflection
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Aardvark.SceneGraph
open Aardvark.SceneGraph.Semantics
open FSharp.Data.Adaptive
open Expecto

module Cone =

    module private Cases =

        let private flags = BindingFlags.Static ||| BindingFlags.Public ||| BindingFlags.NonPublic
        let private coneType = typeof<ISg>.Assembly.GetType("Aardvark.SceneGraph.SgPrimitives+Cone", true)
        let private create = coneType.GetMethod("create", flags).CreateDelegate(typeof<Func<int, IndexedGeometry>>) :?> Func<int, IndexedGeometry>
        let private getSg = coneType.GetMethod("getSg", flags).CreateDelegate(typeof<Func<int, ISg>>) :?> Func<int, ISg>

        // Retain the list-based double-precision construction as a compatibility oracle.
        let private legacy tess =
            let indices = Collections.Generic.List<int>()
            let positions = Collections.Generic.List<V3d>()
            let normals = Collections.Generic.List<V3d>()
            let step = Constant.PiTimesTwo / float tess
            positions.Add V3d.Zero
            normals.Add -V3d.OOI
            let mutable phi = 0.0
            let offset = positions.Count
            let center = offset - 1
            let mutable last = positions.Count + tess - 1
            for i in 0 .. tess - 1 do
                let i = offset + i
                let p = V3d(cos phi, sin phi, 0.0)
                positions.Add p
                normals.Add -V3d.OOI
                indices.Add i; indices.Add last; indices.Add center
                last <- i
                phi <- phi + step
            for i in 0 .. tess - 1 do
                let a0 = phi
                let a1 = a0 + step
                let p0 = V3d(cos a0, sin a0, 0.0)
                let p1 = V3d(cos a1, sin a1, 0.0)
                let p2 = V3d.OOI
                let n0 = V3d(sin a1 - sin a0, cos a0 - cos a1, sin (a1 - a0)) |> Vec.normalize
                indices.Add positions.Count; positions.Add p0; normals.Add n0
                indices.Add positions.Count; positions.Add p1; normals.Add n0
                indices.Add positions.Count; positions.Add p2; normals.Add n0
                phi <- a1
            IndexedGeometry(
                Mode = IndexedGeometryMode.TriangleList,
                IndexArray = indices.ToArray(),
                IndexedAttributes = SymDict.ofList [
                    DefaultSemantic.Positions, positions.MapToArray(fun v -> V3f v) :> Array
                    DefaultSemantic.Normals, normals.MapToArray(fun v -> V3f v) :> Array
                ])

        let private data semantic (g : IndexedGeometry) = g.IndexedAttributes.[semantic] :?> V3f[]
        let private same context expected actual = Expect.isTrue (obj.ReferenceEquals(expected, actual)) context
        let private different context expected actual = Expect.isFalse (obj.ReferenceEquals(expected, actual)) context

        let private geometry context (expected : IndexedGeometry) (actual : IndexedGeometry) =
            Expect.equal actual.Mode expected.Mode (context + ": triangle topology")
            Expect.equal actual.IsIndexed expected.IsIndexed (context + ": indexed representation")
            Expect.equal actual.IsValid expected.IsValid (context + ": validity")
            Expect.equal actual.IsEmpty expected.IsEmpty (context + ": empty state")
            Expect.equal actual.VertexCount expected.VertexCount (context + ": vertex count")
            Expect.equal actual.FaceVertexCount expected.FaceVertexCount (context + ": face vertex count")
            Expect.equal actual.FaceCount expected.FaceCount (context + ": face count")
            Expect.equal (actual.IndexArray.GetType()) typeof<int[]> (context + ": index element type")
            Expect.equal (actual.IndexArray :?> int[]) (expected.IndexArray :?> int[]) (context + ": complete ordered indices and winding")
            Expect.isNull actual.SingleAttributes (context + ": no single attributes")
            Expect.equal actual.IndexedAttributes.Count 2 (context + ": only positions and normals")
            for semantic in [DefaultSemantic.Positions; DefaultSemantic.Normals] do
                let expected, actual = data semantic expected, data semantic actual
                Expect.equal actual.Length expected.Length (context + $": {semantic} length")
                for i in 0 .. expected.Length - 1 do
                    let a, e = actual.[i], expected.[i]
                    for axis, a, e in ["X", a.X, e.X; "Y", a.Y, e.Y; "Z", a.Z, e.Z] do
                        Expect.equal (BitConverter.SingleToInt32Bits a) (BitConverter.SingleToInt32Bits e)
                            (context + $", semantic={semantic}, vertex={i}, axis={axis}: exact bits including nonfinite and signed zero")

        let compatibility() =
            for n in [-17; -1; 0; 1; 2; 3; 7; 16; 31; 127; 1024; 4096] do
                let expected = legacy n
                geometry $"uncached, tessellation={n}" expected (create.Invoke n)
                geometry $"public unit cone, tessellation={n}" expected (Primitives.unitCone n)

        let cachesAndOwnership() =
            for n in [-1; 0; 1; 2; 7; 16] do
                let context = $"tessellation={n}"
                let cached = Primitives.unitCone n
                same (context + ": geometry cache identity") cached (Primitives.unitCone n)
                same (context + ": scene cache identity") (getSg.Invoke n) (getSg.Invoke n)
                let a, b = create.Invoke n, create.Invoke n
                different (context + ": uncached geometry independence") a b
                for semantic in [DefaultSemantic.Positions; DefaultSemantic.Normals] do
                    different (context + $": independent {semantic} arrays") (data semantic a) (data semantic b)
                    different (context + $": cached {semantic} storage not borrowed") (data semantic a) (data semantic cached)
                    (data semantic a).[0] <- V3f(99.0f, 98.0f, 97.0f)
                if n > 0 then
                    different (context + ": independent index arrays") a.IndexArray b.IndexArray
                    (a.IndexArray :?> int[]).[0] <- 0
                geometry (context + ": second construction survives mutation") (legacy n) b
                geometry (context + ": cached geometry survives mutation") (legacy n) cached
            different "distinct geometry cache keys" (Primitives.unitCone 1) (Primitives.unitCone 2)
            different "distinct scene cache keys" (getSg.Invoke 1) (getSg.Invoke 2)

        let private bufferData<'T> (view : BufferView) =
            Expect.equal view.ElementType typeof<'T> "buffer element type"
            (AVal.force view.Buffer :?> ArrayBuffer).Data :?> 'T[]

        let private checkScene context n (color : C4b) (radius : float) (height : float) (sg : ISg) =
            let objects = sg.RenderObjects(Ag.Scope.Root) |> ASet.force |> Seq.toArray
            Expect.equal objects.Length 1 (context + ": one render object")
            let ro = objects.[0] :?> RenderObject
            let expected = Primitives.unitCone n
            Expect.equal ro.Mode expected.Mode (context + ": mode")
            let indices = bufferData<int> (Option.get ro.Indices)
            same (context + ": cached index storage") expected.IndexArray indices
            for semantic in [DefaultSemantic.Positions; DefaultSemantic.Normals] do
                let view = ro.VertexAttributes.TryGetAttribute semantic |> ValueOption.get
                same (context + $": cached {semantic} storage") (data semantic expected) (bufferData<V3f> view)
            let colors = ro.VertexAttributes.TryGetAttribute DefaultSemantic.Colors |> ValueOption.get |> bufferData<C4f>
            Expect.equal colors [|C4f color|] (context + ": constant color including alpha")
            match ro.DrawCalls with
            | DrawCalls.Direct calls ->
                Expect.equal (AVal.force calls) [|DrawCallInfo(FaceVertexCount = expected.FaceVertexCount, InstanceCount = 1)|] (context + ": draw call")
            | _ -> failwith (context + ": expected direct draw calls")
            let trafo = ro.AttributeScope.ModelTrafo |> AVal.force
            Expect.equal trafo.Forward (Trafo3d.Scale(radius, radius, height)).Forward (context + ": radius and height scaling")

        let sceneHelpers() =
            for n in [-1; 0; 1; 2; 7; 32] do
                let color = cval (C4b(17uy, 63uy, 129uy, 93uy))
                let radius, height = cval 0.75, cval 2.5
                let adaptive = Sg.cone n color radius height
                for r, h, c in [0.75, 2.5, color.Value; 0.0, 0.0, C4b.Red; -2.0, -3.0, C4b(9uy, 71uy, 231uy, 47uy)] do
                    transact (fun () -> radius.Value <- r; height.Value <- h; color.Value <- c)
                    let context = $"tessellation={n}, radius={r}, height={h}, color={c}"
                    checkScene (context + ", static") n c r h (Sg.cone' n c r h)
                    checkScene (context + ", adaptive") n c r h adaptive

        let checkedCounts() =
            // Never construct the original implementation with these oversized requests.
            for n in [Int32.MaxValue / 6 + 1; Int32.MaxValue / 4 + 1; Int32.MaxValue] do
                for name, build in ["uncached", create.Invoke; "public", Primitives.unitCone] do
                    let thrown = try build n |> ignore; None with error -> Some error
                    Expect.isTrue (thrown |> Option.exists (fun error -> error :? OverflowException))
                        $"builder={name}, tessellation={n}: reject unrepresentable counts before allocation"

        let allocation() =
            for n in [0; 1; 2; 3; 16; 1024] do
                let mutable last = Unchecked.defaultof<IndexedGeometry>
                for _ in 1 .. 16 do last <- create.Invoke n
                let before = GC.GetAllocatedBytesForCurrentThread()
                for _ in 1 .. 32 do last <- create.Invoke n
                let allocated = GC.GetAllocatedBytesForCurrentThread() - before
                GC.KeepAlive last
                let indices, vertices = if n > 0 then 6L * int64 n, 4L * int64 n + 1L else 0L, 1L
                let budget = 32L * (indices * 4L + vertices * 24L + 4096L)
                Expect.isLessThanOrEqual allocated budget $"tessellation={n}: final arrays plus fixed construction overhead"

    let tests (target : TestTarget) =
        [
            "legacy geometry compatibility",            Cases.compatibility
            "cache identity and independent storage",   Cases.cachesAndOwnership
            "scene helpers preserve geometry",          Cases.sceneHelpers
            "checked output counts",                    Cases.checkedCounts
            "bounded uncached construction allocation", Cases.allocation
        ]
        |> prepareCasesCpu "Cone" target
