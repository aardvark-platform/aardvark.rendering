namespace Aardvark.Rendering.Tests.IndexedGeometry

open System
open System.Reflection
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Aardvark.SceneGraph
open Expecto

module SceneCylinder =

    module private Cases =

        let private factory =
            typeof<ISg>.Assembly.GetType("Aardvark.SceneGraph.SgPrimitives+Cylinder", true)

        let private methodDelegate<'T> name =
            factory.GetMethod(name, BindingFlags.Static ||| BindingFlags.Public ||| BindingFlags.NonPublic)
                   .CreateDelegate(typeof<Func<int, 'T>>) :?> Func<int, 'T>

        let private create = methodDelegate<IndexedGeometry> "create"
        let private getSg = methodDelegate<ISg> "getSg"
        let private samples = [-1024; -17; -1; 0; 1; 2; 3; 7; 16; 31; 127; 1024; 4096]

        // Original builder: preserves accumulated double angles and conversion order.
        let private legacy (tess : int) =
            let indices = System.Collections.Generic.List<int>()
            let positions = System.Collections.Generic.List<V3d>()
            let normals = System.Collections.Generic.List<V3d>()

            let step = Constant.PiTimesTwo / float tess

            // bottom cap
            positions.Add V3d.Zero
            normals.Add -V3d.OOI
            let ic = positions.Count - 1
            let mutable phi = 0.0
            let mutable last = ic + tess
            for i in 0 .. tess - 1 do
                let i = ic + i + 1
                let p = V3d(cos phi, sin phi, 0.0)
                positions.Add p
                normals.Add -V3d.OOI
                indices.Add i; indices.Add last; indices.Add ic
                last <- i
                phi <- phi + step


            // top cap
            positions.Add V3d.OOI
            normals.Add V3d.OOI
            let ic = positions.Count - 1
            let mutable phi = 0.0
            let mutable last = ic + tess
            for i in 0 .. tess - 1 do
                let i = ic + i + 1
                let p = V3d(cos phi, sin phi, 1.0)
                positions.Add p
                normals.Add V3d.OOI
                indices.Add last; indices.Add i; indices.Add ic
                last <- i
                phi <- phi + step

            // side faces
            let ic = positions.Count - 1
            let mutable phi = 0.0
            let mutable lt = ic + 1 + 2 * tess - 1
            let mutable lb = ic + 1 + 2 * tess - 2
            for i in 0 .. tess - 1 do
                let ib = 1 + ic + 2 * i
                let it = ib + 1

                let c = cos phi
                let s = sin phi
                let b = V3d(c, s, 0.0)
                let t = V3d(c, s, 1.0)
                positions.Add b; normals.Add (V3d(c,s,0.0))
                positions.Add t; normals.Add (V3d(c,s,0.0))


                indices.Add lb; indices.Add ib; indices.Add lt
                indices.Add lt; indices.Add ib; indices.Add it

                lt <- it
                lb <- ib

                phi <- phi + step

            let indices = indices.ToArray()
            let positions = positions.MapToArray(fun v -> V3f v)
            let normals = normals.MapToArray(fun v -> V3f v)


            let geometry =
                IndexedGeometry(
                    Mode = IndexedGeometryMode.TriangleList,
                    IndexArray = indices,
                    IndexedAttributes =
                        SymDict.ofList [
                            DefaultSemantic.Positions, positions :> Array
                            DefaultSemantic.Normals, normals :> Array
                        ]
                )

            geometry


        let private vectors semantic (g : IndexedGeometry) = g.IndexedAttributes.[semantic] :?> V3f[]

        let private compare (expected : IndexedGeometry) (actual : IndexedGeometry) context =
            Expect.equal actual.Mode expected.Mode (context + ": mode")
            Expect.equal actual.VertexCount expected.VertexCount (context + ": vertex count")
            Expect.equal actual.FaceVertexCount expected.FaceVertexCount (context + ": draw count")
            Expect.equal actual.SingleAttributes expected.SingleAttributes (context + ": single attributes")
            Expect.equal actual.IndexedAttributes.Count 2 (context + ": attribute count")
            Expect.equal (actual.IndexArray.GetType()) typeof<int[]> (context + ": index storage")
            Expect.sequenceEqual (actual.IndexArray :?> int[]) (expected.IndexArray :?> int[]) (context + ": index order and winding")
            for semantic in [DefaultSemantic.Positions; DefaultSemantic.Normals] do
                let a = vectors semantic actual
                let e = vectors semantic expected
                Expect.equal a.Length e.Length $"{context}, semantic={semantic}: length"
                for i in 0 .. e.Length - 1 do
                    for axis in 0 .. 2 do
                        Expect.equal (BitConverter.SingleToInt32Bits a.[i].[axis]) (BitConverter.SingleToInt32Bits e.[i].[axis])
                            $"{context}, semantic={semantic}, vertex={i}, axis={axis}: exact bits"

        let compatibility () =
            for n in samples do
                let expected = legacy n
                compare expected (create.Invoke n) $"tessellation={n}, uncached"
                compare expected (Primitives.unitCylinder n) $"tessellation={n}, public cached"
                Expect.equal expected.VertexCount (if n > 0 then 4 * n + 2 else 2) $"tessellation={n}: vertices"
                Expect.equal expected.FaceVertexCount (12 * max 0 n) $"tessellation={n}: indices"

        let cacheIdentity () =
            for n in [-1; 0; 1; 3; 16; 127] do
                let cached = Primitives.unitCylinder n
                Expect.isTrue (Object.ReferenceEquals(cached, Primitives.unitCylinder n)) $"tessellation={n}: geometry identity"
                Expect.isTrue (Object.ReferenceEquals(getSg.Invoke n, getSg.Invoke n)) $"tessellation={n}: scene identity"
                let a = create.Invoke n
                let b = create.Invoke n
                Expect.isFalse (Object.ReferenceEquals(a, b)) $"tessellation={n}: independent uncached geometry"
                for semantic in [DefaultSemantic.Positions; DefaultSemantic.Normals] do
                    Expect.isFalse (Object.ReferenceEquals(vectors semantic a, vectors semantic b)) $"tessellation={n}, semantic={semantic}: independent arrays"
                    (vectors semantic a).[0] <- V3f(19.0f, 23.0f, 29.0f)
                if n > 0 then
                    Expect.isFalse (Object.ReferenceEquals(a.IndexArray, b.IndexArray)) $"tessellation={n}: independent indices"
                    (a.IndexArray :?> int[]).[0] <- 42
                compare (legacy n) b $"tessellation={n}: uncached mutation isolation"
                compare (legacy n) cached $"tessellation={n}: cached mutation isolation"

        let unrepresentableCounts () =
            // Candidate only: never issue oversized requests to the original builder.
            for n in [Int32.MaxValue / 12 + 1; Int32.MaxValue / 4; Int32.MaxValue / 4 + 1; Int32.MaxValue] do
                Expect.throwsT<OverflowException> (fun () -> create.Invoke n |> ignore) $"tessellation={n}: reject unrepresentable counts before allocation"

        let allocation () =
            for n in [-1; 0; 1; 2; 3; 16; 128; 1024] do
                for _ in 1 .. 32 do create.Invoke n |> GC.KeepAlive
                let before = GC.GetAllocatedBytesForCurrentThread()
                for _ in 1 .. 32 do create.Invoke n |> GC.KeepAlive
                let allocated = GC.GetAllocatedBytesForCurrentThread() - before
                let budget = 32L * (144L * int64 (max 0 n) + 2048L)
                Expect.isLessThanOrEqual allocated budget $"tessellation={n}: final arrays plus fixed construction overhead"

    let tests (target : TestTarget) =
        [
            "Exact legacy geometry",       Cases.compatibility
            "Cache and storage identity",  Cases.cacheIdentity
            "Unrepresentable counts",      Cases.unrepresentableCounts
            "Uncached allocation",         Cases.allocation
        ]
        |> prepareCasesCpu "Scene cylinder" target
