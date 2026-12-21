namespace Aardvark.Rendering.Tests.Buffer

open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Aardvark.Rendering.Vulkan
open Expecto

module DeviceVolumeTests =

    module private Cases =

        let private layouts =
            let size = V3l(5L, 4L, 6L)
            [
                "packed",     VolumeInfo(size)
                "padded",     VolumeInfo(7L, size, V3l(2L, 13L, 57L))
                "reversed Z", VolumeInfo(7L + 5L * 57L, size, V3l(2L, 13L, -57L))
            ]

        let private ranges =
            // Inclusive Z bounds, expected first plane and count.
            [
                None,    None,    0L, 6L
                Some 2,  Some 4,  2L, 3L
                Some 3,  Some 3,  3L, 1L
                None,    Some 2,  0L, 3L
                Some 4,  None,    4L, 2L
            ]

        // The largest backing index is 339. Include trailing guards in mapped storage.
        let private capacity = 352

        let private checkIndex name actual expected =
            Expect.equal actual expected name
            Expect.isTrue (0L <= actual && actual < int64 capacity) $"{name}: index {actual} outside storage"

        let private checkMatrix name (view : DeviceMatrix<int>) (size : V2l) delta index =
            Expect.equal (view.Info.Origin, view.Size, view.Info.Delta) (index 0L 0L, size, delta) $"{name}: origin, size and strides"
            for y in 0L .. size.Y - 1L do
                for x in 0L .. size.X - 1L do
                    checkIndex $"{name}: ({x}, {y})" (view.Info.Index(x, y)) (index x y)

        let private checkVector name (view : DeviceVector<int>) size delta index =
            Expect.equal (view.Info.Origin, view.Size, view.Info.Delta) (index 0L, size, delta) $"{name}: origin, size and stride"
            for i in 0L .. size - 1L do
                checkIndex $"{name}: element {i}" (view.Info.Index i) (index i)

        let private planes memory check =
            for layout, info in layouts do
                let v = DeviceVolume<int>(memory, info)
                let fullXZ x z = info.Index(x, 2L, z)
                let fullYZ y z = info.Index(3L, y, z)
                check $"{layout}, int XZ"   v.[*, 2, *]  info.Size.XZ info.Delta.XZ fullXZ
                check $"{layout}, int64 XZ" v.[*, 2L, *] info.Size.XZ info.Delta.XZ fullXZ
                check $"{layout}, int YZ"   v.[3, *, *]  info.Size.YZ info.Delta.YZ fullYZ
                check $"{layout}, int64 YZ" v.[3L, *, *] info.Size.YZ info.Delta.YZ fullYZ

                for lo, hi, first, count in ranges do
                    let lo64, hi64 = Option.map int64 lo, Option.map int64 hi
                    let name = $"{layout}, Z={lo}..{hi}"
                    let xz x z = info.Index(1L + x, 2L, first + z)
                    let yz y z = info.Index(3L, 1L + y, first + z)
                    check $"{name}, int XZ"   (v.GetSlice(Some 1, Some 3, 2, lo, hi))         (V2l(3L, count)) info.Delta.XZ xz
                    check $"{name}, int64 XZ" (v.GetSlice(Some 1L, Some 3L, 2L, lo64, hi64)) (V2l(3L, count)) info.Delta.XZ xz
                    check $"{name}, int YZ"   (v.GetSlice(3, Some 1, Some 2, lo, hi))         (V2l(2L, count)) info.Delta.YZ yz
                    check $"{name}, int64 YZ" (v.GetSlice(3L, Some 1L, Some 2L, lo64, hi64)) (V2l(2L, count)) info.Delta.YZ yz

        let private vectors memory check =
            for layout, info in layouts do
                let v = DeviceVolume<int>(memory, info)
                for lo, hi, first, count in ranges do
                    let name = $"{layout}, Z={lo}..{hi}"
                    let index z = info.Index(3L, 2L, first + z)
                    let lo64, hi64 = Option.map int64 lo, Option.map int64 hi
                    check $"{name}, int"   (v.GetSlice(3, 2, lo, hi))       count info.DZ index
                    check $"{name}, int64" (v.GetSlice(3L, 2L, lo64, hi64)) count info.DZ index

        // Inspect slice metadata only; CPU tests never dereference device memory.
        let planeIndices _ = planes Unchecked.defaultof<DevicePtr> checkMatrix
        let vectorIndices _ = vectors Unchecked.defaultof<DevicePtr> checkVector

        let otherAxes _ =
            for layout, info in layouts do
                let v = DeviceVolume<int>(Unchecked.defaultof<DevicePtr>, info)
                for width, xy, x, y, xyz in [
                    "int",   v.[1..3, 1.., 4],     v.[1..3, 2, 4],     v.[3, 1.., 4],     v.[1..3, 1.., 2..4]
                    "int64", v.[1L..3L, 1L.., 4L], v.[1L..3L, 2L, 4L], v.[3L, 1L.., 4L], v.[1L..3L, 1L.., 2L..4L]
                ] do
                    let name = $"{layout}, {width}"
                    checkMatrix $"{name} XY" xy (V2l(3L, 3L)) info.Delta.XY (fun i j -> info.Index(1L + i, 1L + j, 4L))
                    checkVector $"{name} X" x 3L info.DX (fun i -> info.Index(1L + i, 2L, 4L))
                    checkVector $"{name} Y" y 3L info.DY (fun j -> info.Index(3L, 1L + j, 4L))
                    let origin = V3l(1L, 1L, 2L)
                    Expect.equal (xyz.Info.Origin, xyz.Size, xyz.Info.Delta) (info.Index origin, V3l(3L, 3L, 3L), info.Delta) $"{name} XYZ"
                    for z in 0L .. 2L do
                        for y in 0L .. 2L do
                            for x in 0L .. 2L do
                                let p = V3l(x, y, z)
                                Expect.equal (xyz.Info.Index p) (info.Index(origin + p)) $"{name} XYZ: {p}"

        let mapped (runtime : IRuntime) =
            let device = (unbox<Runtime> runtime).Device
            use buffer = device.ReadbackMemory.CreateBuffer(VkBufferUsageFlags.TransferDstBit, uint64 (capacity * sizeof<int>))
            let storage = DeviceVector<int>(buffer.Memory, VectorInfo(capacity))

            let verify name visit =
                let expected = Array.init capacity (fun i -> 1000 + i)
                storage.Mapped(fun data ->
                    for i = 0 to capacity - 1 do data.[i] <- expected.[i]
                )
                let update (index : int64) value =
                    let i = int index
                    Expect.equal value expected.[i] $"{name}: read at {i}"
                    expected.[i] <- -value
                    -value
                visit update
                storage.Mapped(fun data ->
                    for i = 0 to capacity - 1 do
                        Expect.equal data.[i] expected.[i] $"{name}: backing element {i}"
                )

            // Validate every address before touching a mapped slice.
            planes buffer.Memory (fun name view size delta index ->
                checkMatrix name view size delta index
                verify name (fun update ->
                    view.Mapped(fun m ->
                        for z in 0L .. size.Y - 1L do
                            for i in 0L .. size.X - 1L do
                                m.[i, z] <- update (index i z) m.[i, z]
                    )
                )
            )
            vectors buffer.Memory (fun name view size delta index ->
                checkVector name view size delta index
                verify name (fun update ->
                    view.Mapped(fun v ->
                        for z in 0L .. size - 1L do
                            v.[z] <- update (index z) v.[z]
                    )
                )
            )

    let tests (target : TestTarget) =
        [
            if target = TestTarget.Cpu then
                "XZ and YZ plane indices",       Cases.planeIndices
                "Z vector indices",              Cases.vectorIndices
                "Fixed Z and subvolume indices", Cases.otherAxes

            if target = TestTarget.Vulkan then
                "Mapped reads and isolated writes", Cases.mapped
        ]
        |> prepareCases "Device volume slices" target
