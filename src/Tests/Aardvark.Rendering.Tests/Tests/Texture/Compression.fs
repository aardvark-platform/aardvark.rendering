namespace Aardvark.Rendering.Tests.Texture

open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open FSharp.NativeInterop
open Expecto

#nowarn "9"

module TextureCompression =

    open BenchmarkDotNet.Attributes
    open OpenTK.Graphics.OpenGL4

    type OnTheFlyCompression() =
        let mutable app = Unchecked.defaultof<TestApplication>
        let mutable image = Unchecked.defaultof<PixImage<uint8>>

        let finish() =
            let runtime = app.Runtime :?> GL.Runtime
            use __ = runtime.Context.ResourceLock
            GL.Finish()

        [<DefaultValue; Params(128, 512, 1024, 2048, 4096)>]
        val mutable Size : int

        [<GlobalSetup>]
        member x.Setup() =
            app <- TestApplication.create' DebugLevel.None (TestBackend.GL Framework.OpenTK)

            let size = V2i x.Size
            image <- PixImage<uint8>(Col.Format.RGBA, size)

            for c in image.ChannelArray do
                c.SetByIndex(ignore >> Rnd.uint8) |> ignore

        [<GlobalCleanup>]
        member x.Cleanup() =
            app.Complete()
            app.Dispose()

        [<Benchmark>]
        member x.Upload() =
            app.Runtime.PrepareTexture(PixTexture2d(image, TextureParams.None)) |> ignore
            finish()

        [<Benchmark>]
        member x.UploadCompressed() =
            GL.RuntimeConfig.PreferHostSideTextureCompression <- false
            app.Runtime.PrepareTexture(PixTexture2d(image, TextureParams.Compress)) |> ignore
            finish()

        [<Benchmark>]
        member x.UploadHostCompressed() =
            GL.RuntimeConfig.PreferHostSideTextureCompression <- true
            app.Runtime.PrepareTexture(PixTexture2d(image, TextureParams.Compress)) |> ignore
            finish()


    module Cases =

        let private testCompressionUnsigned (mode : CompressionMode) (path : string) (targetPsnr : float) (targetRsme : float) =
            let input = EmbeddedResource.loadPixImage<uint8> path
            let reference = input.Copy()

            match mode with
            | CompressionMode.BC1 ->
                reference.GetMatrix<C4b>().Apply(fun color ->
                    if color.A < 127uy then
                        C4b.Zero
                    else
                        C4b(color.RGB, 255uy)
                ) |> ignore

            | CompressionMode.BC4 _ ->
                reference.GetChannel(Col.Channel.Green).Set(0uy) |> ignore
                reference.GetChannel(Col.Channel.Blue).Set(0uy) |> ignore

            | CompressionMode.BC5 _ ->
                reference.GetChannel(Col.Channel.Blue).Set(0uy) |> ignore

            | _ ->
                ()

            let format =
                match mode with
                | CompressionMode.BC4 _ | CompressionMode.BC5 _ -> PixFormat.ByteRGB
                | _ -> input.PixFormat

            let size = input.Size
            let sizeInBytes = mode |> CompressionMode.sizeInBytes size.XYI

            let compressed = NativePtr.alloc<uint8> (int sizeInBytes)
            let output = PixImage.Create(format, int64 size.X, int64 size.Y).AsPixImage<uint8>()

            try
                let pCompressed = NativePtr.toNativeInt compressed

                PixImage.pin input (fun input ->
                    BlockCompression.encode mode input.Address input.Info pCompressed
                )

                PixImage.pin output (fun output ->
                    BlockCompression.decode mode V2i.Zero size pCompressed output.Address output.Info
                )

                let psnr = PixImage.peakSignalToNoiseRatio reference output
                let rmse = PixImage.rootMeanSquaredError reference output
                Expect.isGreaterThan psnr targetPsnr "Bad peak-signal-to-noise ratio"
                Expect.isLessThan rmse targetRsme "Bad root-mean-square error"

            finally
                NativePtr.free compressed

        let private testCompressionSigned (mode : CompressionMode) (path : string) (targetPsnr : float) (targetRsme : float) =
            let input = EmbeddedResource.loadPixImage<uint8> path
            let reference = input.Copy()

            match mode with
            | CompressionMode.BC1 ->
                reference.GetMatrix<C4b>().Apply(fun color ->
                    if color.A < 127uy then
                        C4b.Zero
                    else
                        C4b(color.RGB, 255uy)
                ) |> ignore

            | CompressionMode.BC4 _ ->
                reference.GetChannel(Col.Channel.Green).Set(0uy) |> ignore
                reference.GetChannel(Col.Channel.Blue).Set(0uy) |> ignore

            | CompressionMode.BC5 _ ->
                reference.GetChannel(Col.Channel.Blue).Set(0uy) |> ignore

            | _ ->
                ()

            let sinput =
                PixImage<int8>(
                    Col.Format.RGB,
                    input.Volume.Map(fun x -> int8 (min ((int16 x) - 127s) 127s))
                )

            let size = input.Size
            let sizeInBytes = mode |> CompressionMode.sizeInBytes size.XYI

            let compressed = NativePtr.alloc<uint8> (int sizeInBytes)
            let soutput = PixImage.Create(PixFormat.SByteRGB, int64 size.X, int64 size.Y).AsPixImage<int8>()

            try
                let pCompressed = NativePtr.toNativeInt compressed

                PixImage.pin sinput (fun input ->
                    BlockCompression.encode mode input.Address input.Info pCompressed
                )

                PixImage.pin soutput (fun output ->
                    BlockCompression.decode mode V2i.Zero size pCompressed output.Address output.Info
                )

                let output =
                    PixImage<uint8>(
                        Col.Format.RGB,
                        soutput.Volume.Map(fun x -> uint8 ((int16 x) + 127s))
                    )

                match mode with
                | CompressionMode.BC4 _ ->
                    output.GetChannel(Col.Channel.Green).Set(0uy) |> ignore
                    output.GetChannel(Col.Channel.Blue).Set(0uy) |> ignore

                | CompressionMode.BC5 _ ->
                    output.GetChannel(Col.Channel.Blue).Set(0uy) |> ignore

                | _ ->
                    ()

                let psnr = PixImage.peakSignalToNoiseRatio reference output
                let rmse = PixImage.rootMeanSquaredError reference output
                Expect.isGreaterThan psnr targetPsnr "Bad peak-signal-to-noise ratio"
                Expect.isLessThan rmse targetRsme "Bad root-mean-square error"

            finally
                NativePtr.free compressed

        let private testMirrorCopy (mode : CompressionMode) (path : string) (region : Box2i) =
            let input = path |> EmbeddedResource.loadPixImage<uint8> |> PixImage.cropped region

            let format =
                match mode with
                | CompressionMode.BC4 _ | CompressionMode.BC5 _ -> Col.Format.RGB
                | _ -> input.Format

            let input = PixImage<uint8>(format, input.Volume)

            let size = input.Size
            let blockSize = mode |> CompressionMode.blockSize
            let sizeInBytes = mode |> CompressionMode.sizeInBytes size.XYI

            let pBuffer1 = NativePtr.alloc<uint8> (int sizeInBytes)
            let output1 = PixImage.Create(input.PixFormat, int64 size.X, int64 size.Y).AsPixImage<uint8>()

            let pBuffer2 = NativePtr.alloc<uint8> (int sizeInBytes)
            let output2 = PixImage.Create(input.PixFormat, int64 size.X, int64 size.Y).AsPixImage<uint8>()

            try
                let compressed = NativePtr.toNativeInt pBuffer1
                let mirrored = NativePtr.toNativeInt pBuffer2

                PixImage.pin input (fun input ->
                    BlockCompression.encode mode input.Address input.Info compressed
                )

                BlockCompression.mirrorCopy mode size compressed mirrored

                PixImage.pin output1 (fun output ->
                    BlockCompression.decode mode V2i.Zero size compressed output.Address output.Info
                )

                PixImage.pin output2 (fun output ->
                    BlockCompression.decode mode V2i.Zero size mirrored output.Address output.Info
                )

                let output2 = output2.Transformed(ImageTrafo.MirrorY).AsPixImage<uint8>()

                if size.Y < blockSize || size.Y % blockSize = 0 then
                    // aligned or single block row -> no artifacts
                    PixImage.compare V2i.Zero output1 output2

                else
                    // if unaligned we lose some (at most 3) pixel rows, rest is equal (shifted though)
                    let rem = blockSize - (size.Y % blockSize)

                    let o1 =
                        let region = Box2i.FromMinAndSize(0, rem, size.X, size.Y - rem)
                        output1 |> PixImage.cropped region

                    let o2 =
                        let region = Box2i.FromMinAndSize(0, 0, size.X, size.Y - rem)
                        output2 |> PixImage.cropped region

                    PixImage.compare V2i.Zero o1 o2

                    // the new pixel rows are copied from the last row (similar to texture clamp wrap mode)
                    let lastRow =
                        let region = Box2i.FromMinAndSize(0, size.Y - 1, size.X, 1)
                        output1 |> PixImage.cropped region

                    for i = 0 to rem - 1 do
                        let region = Box2i.FromMinAndSize(0, size.Y - 1 - i, size.X, 1)
                        let row = output2 |> PixImage.cropped region
                        PixImage.compare V2i.Zero lastRow row

            finally
                NativePtr.free pBuffer1
                NativePtr.free pBuffer2

        let encodeBC1() =
            testCompressionUnsigned CompressionMode.BC1 "data/spiral.png" 6.8 4.2

        let encodeBC1a() =
            testCompressionUnsigned CompressionMode.BC1 "data/spiral_alpha.png" 13.5 3.32

        let mirrorCopyBC1 (height : int) () =
            let region = Box2i.FromMinAndSize(0, 0, 134, height)
            testMirrorCopy CompressionMode.BC1 "data/spiral.png" region


        let encodeBC2() =
            testCompressionUnsigned CompressionMode.BC2 "data/spiral_alpha.png" 6.4 4.28

        let mirrorCopyBC2 (height : int) () =
            let region = Box2i.FromMinAndSize(75, 59, 192, height)
            testMirrorCopy CompressionMode.BC2 "data/spiral_alpha.png" region


        let encodeBC3() =
            testCompressionUnsigned CompressionMode.BC3 "data/spiral_alpha.png" 6.8 4.18

        let mirrorCopyBC3 (height : int) () =
            let region = Box2i.FromMinAndSize(75, 59, 192, height)
            testMirrorCopy CompressionMode.BC3 "data/spiral_alpha.png" region


        let encodeBC4u() =
            testCompressionUnsigned (CompressionMode.BC4 false) "data/spiral.png" 51.9 0.65

        let encodeBC4s() =
            testCompressionSigned (CompressionMode.BC4 true) "data/spiral.png" 51.0 0.72

        let mirrorCopyBC4 (height : int) () =
            let region = Box2i.FromMinAndSize(0, 0, 134, height)
            testMirrorCopy (CompressionMode.BC4 false) "data/spiral.png" region


        let encodeBC5u() =
            testCompressionUnsigned (CompressionMode.BC5 false) "data/spiral.png" 48.3 0.98

        let encodeBC5s() =
            testCompressionSigned (CompressionMode.BC5 true) "data/spiral.png" 46.5 1.06

        let mirrorCopyBC5 (height : int) () =
            let region = Box2i.FromMinAndSize(0, 0, 134, height)
            testMirrorCopy (CompressionMode.BC5 false) "data/spiral.png" region

        let modes =
            [ CompressionMode.BC1, 8n
              CompressionMode.BC2, 16n
              CompressionMode.BC3, 16n
              CompressionMode.BC4 false, 8n
              CompressionMode.BC4 true, 8n
              CompressionMode.BC5 false, 16n
              CompressionMode.BC5 true, 16n
              CompressionMode.BC6h, 16n
              CompressionMode.BC7, 16n ]

        // Independent, widened reference calculation: BC blocks have no depth extent.
        let private blocksXY n = max 1L ((int64 n + 3L) / 4L) |> int
        let private expectedBlocks (size : V3i) = V3i(blocksXY size.X, blocksXY size.Y, max 1 size.Z)
        let private expectedBytes (blocks : V3i) bytesPerBlock =
            nativeint blocks.X * nativeint blocks.Y * nativeint blocks.Z * bytesPerBlock

        let blocks4x4x1 mode bytesPerBlock () =
            Expect.equal (CompressionMode.blockSize mode) 4 "Scalar XY block size"
            Expect.equal (CompressionMode.bytesPerBlock mode) bytesPerBlock "Bytes per block"
            for width in [1; 2; 3; 4; 5; 7; 8; 9] do
                for height in [1; 3; 4; 5; 8; 9] do
                    for depth in [1; 2; 3; 4; 5; 7; 8; 9] do
                        let size = V3i(width, height, depth)
                        let blocks = expectedBlocks size
                        Expect.equal (CompressionMode.numberOfBlocks size mode) blocks $"Block count for {size}"
                        Expect.equal (CompressionMode.sizeInBytes size mode) (expectedBytes blocks bytesPerBlock) $"Byte count for {size}"

        let compatibility mode bytesPerBlock () =
            for width in [1; 3; 4; 5; 16; 127; 256] do
                for height in [1; 3; 4; 5; 16; 127; 256] do
                    let size = V3i(width, height, 1)
                    let previous = max 1 ((size + 3) / 4)
                    Expect.equal (CompressionMode.numberOfBlocks size mode) previous $"Block count for {size}"
                    Expect.equal (CompressionMode.sizeInBytes size mode) (expectedBytes previous bytesPerBlock) $"Byte count for {size}"

        let representableLargeByteCounts mode bytesPerBlock () =
            if System.IntPtr.Size = 8 then
                // XY, XYZ, and byte products exceed Int32 without allocating payloads.
                for size in [V3i(262144, 262144, 1); V3i(65536, 65536, 16); V3i(65536, 65536, 1);
                             V3i(System.Int32.MaxValue, 5, 1); V3i(5, System.Int32.MaxValue, 1);
                             V3i(1, 1, System.Int32.MaxValue)] do
                    let blocks = expectedBlocks size
                    Expect.equal (CompressionMode.numberOfBlocks size mode) blocks $"Large block count for {size}"
                    Expect.equal (CompressionMode.sizeInBytes size mode) (expectedBytes blocks bytesPerBlock) $"Large byte count for {size}"

        let uncompressedLayoutUnchanged () =
            Expect.equal (CompressionMode.blockSize CompressionMode.None) 1 "Uncompressed block size"
            Expect.equal (CompressionMode.bytesPerBlock CompressionMode.None) 0n "Uncompressed bytes per block"
            for size in [V3i.Zero; V3i(-3, 0, -1); V3i.One; V3i(5, 7, 9); V3i(System.Int32.MaxValue)] do
                Expect.equal (CompressionMode.numberOfBlocks size CompressionMode.None) (max 1 size) "Uncompressed block count"
                Expect.equal (CompressionMode.sizeInBytes size CompressionMode.None) 0n "Uncompressed byte count"

        let minimumBlockCountUnchanged () =
            for mode, bytesPerBlock in modes do
                for size in [V3i.Zero; V3i(-3, 0, -1)] do
                    Expect.equal (CompressionMode.numberOfBlocks size mode) V3i.One "At least one block per axis"
                    Expect.equal (CompressionMode.sizeInBytes size mode) bytesPerBlock "At least one block"

    module private NativeEndpointEncoding =

        open System

        let private variants = [CompressionMode.BC1, 3; CompressionMode.BC1, 4; CompressionMode.BC2, 4; CompressionMode.BC3, 4]
        let private patterns = ["black"; "white"; "solid"; "red-green"; "blue-yellow"; "varied"]
        let private tinySizes = [V2i(1, 1); V2i(1, 2); V2i(2, 1)]
        let private blockSizes = [V2i(1, 3); V2i(3, 1); V2i(3, 2); V2i(2, 3); V2i(4, 1); V2i(1, 4); V2i(4, 4); V2i(7, 5); V2i(8, 8)]

        let private encode mode channels pattern (size : V2i) layout alpha seed fill =
            let dx, dy, dc =
                match layout with
                | "packed" -> int64 channels, int64 (size.X * channels), 1L
                | "padded" -> int64 (channels + 3), int64 (size.X * (channels + 3) + 11), 1L
                | _ -> -1L, -(int64 size.X + 3L), (int64 size.X + 3L) * int64 size.Y + 5L
            let origin = 16L - min 0L ((int64 size.X - 1L) * dx) - min 0L ((int64 size.Y - 1L) * dy)
            let last = origin + max 0L ((int64 size.X - 1L) * dx) + max 0L ((int64 size.Y - 1L) * dy) + int64 (channels - 1) * dc
            let source = Array.create (int last + 17) 0xCDuy
            let info = VolumeInfo(origin, V3l(size.X, size.Y, channels), V3l(dx, dy, dc))
            let mutable state = uint32 seed
            let next() =
                state <- 1664525u * state + 1013904223u
                byte (state >>> 24)
            for y in 0 .. size.Y - 1 do
                for x in 0 .. size.X - 1 do
                    let color =
                        match pattern with
                        | "black" -> C3b(0uy)
                        | "white" -> C3b(255uy)
                        | "solid" -> C3b(128uy, 97uy, 33uy)
                        | "red-green" -> if (x + y) % 2 = 0 then C3b(255uy, 0uy, 0uy) else C3b(0uy, 255uy, 0uy)
                        | "blue-yellow" -> if (x + y) % 2 = 0 then C3b(0uy, 0uy, 255uy) else C3b(24uy, 231uy, 0uy)
                        | _ -> C3b(next(), next(), next())
                    for c in 0 .. channels - 1 do
                        let value =
                            if c < 3 then color.[c]
                            elif alpha = "opaque" then 255uy
                            elif alpha = "transparent" then 0uy
                            else [|0uy; 126uy; 127uy; 128uy; 254uy; 255uy|].[(x + size.X * y) % 6]
                        source.[int (origin + int64 x * dx + int64 y * dy + int64 c * dc)] <- value
            let snapshot = Array.copy source
            let count = int (CompressionMode.sizeInBytes size.XYI mode)
            let output = Array.create (count + 32) 0xCDuy
            Array.fill output 16 count fill
            source |> NativePtr.pinArr (fun src -> output |> NativePtr.pinArr (fun dst -> BlockCompression.encode mode src.Address info (dst.Address + 16n)))
            let context = $"mode={mode}, channels={channels}, pattern={pattern}, size={size}, layout={layout}, alpha={alpha}, seed={seed}, fill={fill}"
            if source <> snapshot then failwith (context + ": source or source padding modified")
            for i in 0 .. 15 do
                if output.[i] <> 0xCDuy || output.[16 + count + i] <> 0xCDuy then failwith (context + $": destination guard={i} modified")
            context, output

        let private samples sizes mode channels pattern =
            seq {
                for size in sizes do
                    for layout in ["packed"; "padded"; "planar mirrored"] do
                        for alpha in (if channels = 3 then ["opaque"] else ["opaque"; "transparent"; "thresholds"]) do
                            for seed in (if pattern = "varied" then [1; 917; 131071] else [0]) do
                                for fill in [0uy; 0xA5uy] do
                                    yield encode mode channels pattern size layout alpha seed fill
            }

        let private digest samples =
            use hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256)
            for _, output in samples do hash.AppendData(output : byte[])
            hash.GetHashAndReset() |> Convert.ToHexString

        // SHA-256 freezes complete legacy byte streams, including destination prefills
        // and guards, without duplicating palette, selector or alpha implementation.
        // Rows are BC1 RGB, BC1 RGBA, BC2 RGBA and BC3 RGBA; columns follow patterns.
        let private tinyExpected = [|
            [|
                "C41893D3324DFD51DA10543013FD4E24245D92DE4FF66477551F75928F522418"
                "FA8DCDBA6B0A8E0C6F047E979BE847BB0D4A361345DDE40C6B06848E7DC7B6CA"
                "1E756A4B8B5AC21FF4600BE9E449237DA1C8A050E18A1A6D6C03A00A05A9C3C3"
                "B334E942D5CCD56840D8BF69E1B5B32B354E8FC7C75A07AFBF9A25F072B1F520"
                "A2A5A6CFAA82406D5797F2A35DC4E0401383D3DB893E6E3E4FA862F8E6C87A56"
                "630AB7D2477E603A35D29D316297B070E3DE9FBFFD8D881CCA8DB681AF6CCA2E"
            |]
            [|
                "95B2F91FCAB3758B082BDA01EBB19A2C8EBB95AD0A9ABC99A66F6576886B1619"
                "A9EC783A9C277EBED832A5ACB304FB8519E4ECDCCDD1C0A58D194E1FB7F2504B"
                "72F0CAAAA8DE5546CEBE9263B7E06119F0E99A66FA56D9FA66A84122FD1A73C4"
                "E2C689519D17AB6A8E5C03ACB928566E6AC2B194168FE708344FE048E8525F9A"
                "12BA57FED2E0AAA5F80A7E0F9070FFC3B650D52CEF6C0EEDFC8A10CE879C2FE2"
                "84EA81704722DDE8F3633A4ABF4931174EE313B3973396D25F88ECC7D2FB78FC"
            |]
            [|
                "2FCD3596F8379700E5DB44EB1FEA89DDF72757EA3DA3043665F67E249FC52175"
                "6DB9670DCA851CFCCD9E7C1A42E0F5BF39420DCE0C734F00D2BFA3B5362284EC"
                "3D57C73C923E88F843B53C5BF6AF35E9AA10FE5564FA84E0C6BB1607A882AAF3"
                "8888CBF91E93E97B034C6354E5934C08E16D4B07F951BD749EE20FB90D3E4B3D"
                "2CE3EBF16E0420BFDDDA00AECB35FB18023D4ACBC9ABB972F7B356734841C7E9"
                "EE4B5B70592C1178CA67079BBF8E32C83A8721B8251E39077610C0829ABF223A"
            |]
            [|
                "68DE1153D8E73A7B2C9F7811D608CB4D0F23961CFBD17EC9B52460F52AB7000D"
                "EE82ADB8AF1828527B617F4B1A9E0D49BEE91D4AF29705536FCE92C6945B0D5D"
                "7A2A140D33E5607DB981A8FFD4ED8C90B3C792AF5BDB4C47FBD3D7D517421214"
                "D357276F3CBB125E577DCE28E984A4483251E836AF04C212E9FA8D853D2F3A88"
                "BDC617C7E02198CEEEFF4CA12B73FAAC0E3B5E30894B658FEDBACD658C3A98DA"
                "84894F6DCE7C0977EDD7D331A985C648AE19EFBF0A7617F0688D2F2D2897DD56"
            |]
        |]

        let private blocksExpected = [|
            [|
                "29F4E586645212143CE2F834CBE765D03755364E589F4B50CFF01162D1846D80"
                "655E7CB1CC86761BDD73D21815019B53FF6804471F4530A9477D687B2EB2ADA5"
                "365DFB12F68BD7BF2B5D31068CC35CB94E9F649AE4EA349F936E5518106A8FD0"
                "F3236B7C0E8275E4F0699EB655FED5F3FE0E69D1E1734DED925733785E7AF5CD"
                "F6A6DC20D1779CD8527824D33A6D6D88A12461CA855A5540B5E599B91B42BF79"
                "FE571BA920E8204CAAB5AE44210BCD50B26AA08505D8EAAF6084E3655F56FD4C"
            |]
            [|
                "84A2F0AEADBD960DC802365B4D34BB6BCE3E2C9E015DC7E837555646BA6302FB"
                "4649D43F39B3B5ACB48246E606D8EA600AFE2DD0F01B4935D6888A70DAE53B7E"
                "11DEDF5B6AB8B787D3D26EF1FB17FBC5B246BF2BF61CE2F1E0C155CBC9257A73"
                "ED0A93C9112181E3C9B67720E1768DD335B97F20D1603CF170414C786DBE12BB"
                "540B1C6AAC04E0743B16E3CD00AD9BDD08A2CD20E54AC899BB41BDEB7BFE7270"
                "91C320CADD2BF839DD7BE7273504288E9266480DB8081C35529DFF985FC0219C"
            |]
            [|
                "C06832333BB1B63AE2DBD1AE62ADF31D3DEA1A1352110BBC595AC22C535383C2"
                "3589AE6CA65E34EE765DC6C806D1B878B7127512FD2BD462462B0EF44434CE79"
                "2195717C30B8D8AFAF0126F332979A26656522600D734764B96318F726CBCBD7"
                "7450EEEC62FD9F3000C1A830547E0307926F4B03CDB68EDAB845B08AD78E5039"
                "617EC05B69BFC2A0645EBE0DBB2D5AB508A038FA9C13DB3D1802797EF5D79444"
                "3C178DD9717F4E4BD0062F8AC7AEB4A67EDE9B89AF9E958106CD01E9D21E9C8E"
            |]
            [|
                "FF4B1FE56272C8FEA1CB7A10BA513278E41CD7622C716A79770F74543C32D950"
                "65161BF8F0DB649230D24F6AFA2E2D5EF1AC5237ADFA722E7E28F7540A452844"
                "C0100AB10BD9501E196A448E0E4A984F38FD129E79FA311B72A7C4CCA55BAEDC"
                "40A2430D3A8CB8B765EFBA13C48870303678340BD6061F8BEAFE22249BA5ADAF"
                "DA8205D73390288EFB4227073F393FA61C6B74CD046737118F1C999E99B23196"
                "08B9AC9843D8CBF53AFEF37C51FB8540346B6EED87411F00D8D84AB608407124"
            |]
        |]

        let private check family (sizes : V2i list) (expected : string[][]) =
            for i in 0 .. variants.Length - 1 do
                let mode, channels = variants.[i]
                for j in 0 .. patterns.Length - 1 do
                    let pattern = patterns.[j]
                    let values = samples sizes mode channels pattern |> Seq.toArray
                    let count = sizes.Length * 3 * (if channels = 3 then 1 else 3) * (if pattern = "varied" then 3 else 1) * 2
                    let context = $"family={family}, mode={mode}, channels={channels}, pattern={pattern}, sizes={sizes}, layouts=packed/padded/planar mirrored, alpha=opaque/transparent/thresholds, seeds=0/1/917/131071, fills=0/A5"
                    Expect.equal values.Length count (context + ": all fixture combinations encoded")
                    Expect.equal (digest values) expected.[i].[j] (context + ": byte-identical complete encoded stream")

        let tinyBytes() = check "tiny fast path" tinySizes tinyExpected
        let blockBytes() = check "PCA blocks and images" blockSizes blocksExpected

        let allocation() =
            let flags = System.Reflection.BindingFlags.Static ||| System.Reflection.BindingFlags.Public ||| System.Reflection.BindingFlags.NonPublic
            let typ = typeof<IRuntime>.Assembly.GetType("Aardvark.Rendering.BlockCompression+BC1", true)
            let encode = typ.GetMethod("encode", flags).CreateDelegate(typeof<Action<V2i, nativeint, VolumeInfo, nativeint>>) :?> Action<V2i, nativeint, VolumeInfo, nativeint>
            for size, budget in [V2i(1, 2), 448L; V2i(3, 2), 512L; V2i(4, 4), 720L] do
                let source = Array.init (size.X * size.Y * 4) (fun i -> byte ((i * 73 + 19) % 256))
                let info = VolumeInfo(0L, V3l(size.X, size.Y, 4), V3l(4, size.X * 4, 1))
                let output = Array.zeroCreate<byte> 8
                source |> NativePtr.pinArr (fun src -> output |> NativePtr.pinArr (fun dst ->
                    for _ in 1 .. 256 do encode.Invoke(V2i.Zero, src.Address, info, dst.Address)
                    let before = GC.GetAllocatedBytesForCurrentThread()
                    for _ in 1 .. 256 do encode.Invoke(V2i.Zero, src.Address, info, dst.Address)
                    let bytes = GC.GetAllocatedBytesForCurrentThread() - before
                    Expect.isLessThanOrEqual bytes (256L * budget) $"size={size}: bounded block-path allocation without RGB endpoint array"
                ))

    module private EndpointEncoding =

        let private modes = [CompressionMode.BC1; CompressionMode.BC2; CompressionMode.BC3]

        // Exactly representable RGB565 pairs with equal channel sums: the all-ones PCA seed is orthogonal to their variation.
        let private pairs = [|
            "red/green",    C3b(255uy, 0uy, 0uy),   C3b(0uy, 255uy, 0uy),   0xF800us, 0x07E0us
            "green/blue",   C3b(0uy, 255uy, 0uy),   C3b(0uy, 0uy, 255uy),   0x07E0us, 0x001Fus
            "blue/red",     C3b(0uy, 0uy, 255uy),   C3b(255uy, 0uy, 0uy),   0x001Fus, 0xF800us
            "cyan/magenta", C3b(0uy, 255uy, 255uy), C3b(255uy, 0uy, 255uy), 0x07FFus, 0xF81Fus
            // The largest covariance diagonal is Z, rather than the X/Y ties above.
            "blue/yellow-green", C3b(0uy, 0uy, 255uy), C3b(24uy, 231uy, 0uy), 0x001Fus, 0x1F20us
        |]

        let private check context mode (size : V2i) pixel word expected =
            let context = $"{context}, {mode}, size={size}"
            let input = PixImage<byte>(Col.Format.RGBA, size)
            let mutable inputPixels = input.GetMatrix<C4b>()
            for y in 0 .. size.Y - 1 do
                for x in 0 .. size.X - 1 do
                    inputPixels.[x, y] <- pixel x y
            let original = Array.copy input.Data
            let output = PixImage<byte>(Col.Format.RGBA, size)
            let blocksX, blocksY = (size.X + 3) / 4, (size.Y + 3) / 4
            let blockBytes, colorOffset = if mode = CompressionMode.BC1 then 8, 0 else 16, 8
            let payloadSize = blocksX * blocksY * blockBytes
            let compressed = Array.create (payloadSize + 32) 0xCDuy
            compressed |> NativePtr.pinArr (fun data ->
                try
                    PixImage.pin input (fun src -> BlockCompression.encode mode src.Address src.Info (data.Address + 16n))
                    PixImage.pin output (fun dst -> BlockCompression.decode mode V2i.Zero size (data.Address + 16n) dst.Address dst.Info)
                with error -> failtestf "%s: %O" context error
            )
            Expect.equal input.Data original $"{context}: encoding modified source pixels"
            for i in 0 .. 15 do
                Expect.equal compressed.[i] 0xCDuy $"{context}: prefix guard {i}"
                Expect.equal compressed.[16 + payloadSize + i] 0xCDuy $"{context}: suffix guard {i}"

            // Check endpoint words independently of decoding: two identical erroneous endpoints must not pass.
            for by in 0 .. blocksY - 1 do
                for bx in 0 .. blocksX - 1 do
                    let mutable lo, hi, transparent = System.UInt16.MaxValue, 0us, false
                    for y in by * 4 .. min (size.Y - 1) (by * 4 + 3) do
                        for x in bx * 4 .. min (size.X - 1) (bx * 4 + 3) do
                            lo <- min lo (word x y)
                            hi <- max hi (word x y)
                            transparent <- transparent || (pixel x y).A < 127uy
                    let expectedEndpoints = if mode = CompressionMode.BC1 && transparent then lo, hi else hi, lo
                    let offset = 16 + (by * blocksX + bx) * blockBytes + colorOffset
                    let readWord offset = uint16 compressed.[offset] ||| (uint16 compressed.[offset + 1] <<< 8)
                    Expect.equal (readWord offset, readWord (offset + 2)) expectedEndpoints
                        $"{context}, block=({bx},{by}): RGB565 endpoints"
            let decoded = output.GetMatrix<C4b>()
            for y in 0 .. size.Y - 1 do
                for x in 0 .. size.X - 1 do
                    Expect.equal decoded.[x, y] (expected x y) $"{context}, pixel=({x},{y})"

        let private checkPair context mode size pairAt second alpha =
            let pixel x y =
                let _, a, b, _, _ = pairAt x y
                let color : C3b = if second x y then b else a
                C4b(color, alpha x y)
            let word x y =
                let _, _, _, a, b = pairAt x y
                if second x y then b else a
            let expected x y =
                let color = pixel x y
                if mode <> CompressionMode.BC1 then color
                elif color.A < 127uy then C4b.Zero
                else C4b(color.RGB, 255uy)
            check context mode size pixel word expected

        let chromaticBlocks() =
            for mode in modes do
                for (name, _, _, _, _) as pair in pairs do
                    for pattern in ["checkerboard"; "columns"; "rows"] do
                        for reverse in [false; true] do
                            let second x y =
                                let value =
                                    match pattern with
                                    | "columns" -> x >= 2
                                    | "rows" -> y >= 2
                                    | _ -> (x + y) % 2 <> 0
                                value <> reverse
                            checkPair $"{name}, {pattern}, reverse={reverse}" mode (V2i(4))
                                (fun _ _ -> pair) second (fun _ _ -> 255uy)

        let partialAndMultipleBlocks() =
            for mode in modes do
                for size in [V2i(3, 2); V2i(2, 3); V2i(4, 1); V2i(1, 4); V2i(8, 8); V2i(7, 6); V2i(9, 5)] do
                    for firstPair in 0 .. pairs.Length - 1 do
                        let pairAt x y = pairs.[(firstPair + x / 4 + (y / 4) * ((size.X + 3) / 4)) % pairs.Length]
                        checkPair $"mixed blocks, first pair={firstPair}" mode size pairAt
                            (fun x y -> (x + y) % 2 <> 0) (fun _ _ -> 255uy)

        let solidAndGrayscale() =
            for mode in modes do
                for size in [V2i(4); V2i(3, 2); V2i(7, 5)] do
                    for color, word, reconstructed in [
                        C3b(0uy), 0x0000us, C3b(0uy)
                        C3b(255uy), 0xFFFFus, C3b(255uy)
                        C3b(255uy, 0uy, 0uy), 0xF800us, C3b(255uy, 0uy, 0uy)
                        C3b(0uy, 255uy, 0uy), 0x07E0us, C3b(0uy, 255uy, 0uy)
                        C3b(0uy, 0uy, 255uy), 0x001Fus, C3b(0uy, 0uy, 255uy)
                        C3b(128uy), 0x8410us, C3b(132uy, 130uy, 132uy)
                    ] do
                        check $"solid {color}" mode size (fun _ _ -> C4b color) (fun _ _ -> word) (fun _ _ -> C4b reconstructed)
                for size in [V2i(4); V2i(8, 4)] do
                    let pixel x _ = C4b(C3b(byte ((x % 4) * 85)))
                    let words = [| 0x0000us; 0x52AAus; 0xAD55us; 0xFFFFus |]
                    let word x _ = words.[x % 4]
                    check "four grayscale levels" mode size pixel word pixel

        let tinyBlocks() =
            for mode in modes do
                for (name, _, _, _, _) as pair in pairs do
                    for size in [V2i(1); V2i(1, 2); V2i(2, 1)] do
                        for reverse in [false; true] do
                            checkPair $"{name}, tiny block, reverse={reverse}" mode size (fun _ _ -> pair)
                                (fun x y -> ((x + y) % 2 <> 0) <> reverse) (fun _ _ -> 255uy)

        let alpha() =
            for mode in modes do
                let alphas =
                    match mode with
                    | CompressionMode.BC1 -> [| 0uy; 126uy; 127uy; 255uy |]
                    | CompressionMode.BC2 -> Array.init 16 (fun i -> byte (17 * i))
                    | _ -> [| 255uy; 0uy; 218uy; 182uy; 145uy; 109uy; 72uy; 36uy |]
                for (name, _, _, _, _) as pair in pairs do
                    for values in [alphas; [| 0uy |]; [| 255uy |]] do
                        checkPair (sprintf "%s, alpha=%A" name values) mode (V2i(4)) (fun _ _ -> pair)
                            (fun x y -> (x + y) % 2 <> 0) (fun x y -> values.[(y * 4 + x) % values.Length])

    module private Handcrafted =

        // Literal RGB565 endpoints, four-color palettes and BC1 midpoints; no encoder or production interpolation oracle.
        let private palettes = [|
            "ascending black/white", 0x0000us, 0xFFFFus,
                [| C3b(0uy); C3b(255uy); C3b(85uy); C3b(170uy) |], C3b(128uy)
            "equal red", 0xF800us, 0xF800us,
                Array.create 4 (C3b(255uy, 0uy, 0uy)), C3b(255uy, 0uy, 0uy)
            "descending white/black", 0xFFFFus, 0x0000us,
                [| C3b(255uy); C3b(0uy); C3b(170uy); C3b(85uy) |], C3b(128uy)
            "ascending rounded components", 0x0821us, 0x1062us,
                [| C3b(8uy, 4uy, 8uy); C3b(16uy, 12uy, 16uy); C3b(11uy, 7uy, 11uy); C3b(13uy, 9uy, 13uy) |], C3b(12uy, 8uy, 12uy)
            "descending rounded components", 0x1062us, 0x0821us,
                [| C3b(16uy, 12uy, 16uy); C3b(8uy, 4uy, 8uy); C3b(13uy, 9uy, 13uy); C3b(11uy, 7uy, 11uy) |], C3b(12uy, 8uy, 12uy)
            "ascending distinct RGB", 0x17E5us, 0xD1B7us,
                [| C3b(16uy, 255uy, 41uy); C3b(214uy, 52uy, 189uy); C3b(82uy, 187uy, 90uy); C3b(148uy, 120uy, 140uy) |], C3b(115uy, 154uy, 115uy)
        |]

        let private alphaCases = function
            | CompressionMode.BC1 -> [| Array.empty<byte>, Array.create 16 255uy |]
            | CompressionMode.BC2 -> [|
                Array.create 8 255uy, Array.create 16 255uy
                [| 0x10uy; 0x32uy; 0x54uy; 0x76uy; 0x98uy; 0xBAuy; 0xDCuy; 0xFEuy |], Array.init 16 (fun i -> byte (17 * i))
              |]
            | CompressionMode.BC3 -> [|
                [| 255uy; 255uy; 0uy; 0uy; 0uy; 0uy; 0uy; 0uy |], Array.create 16 255uy
                // The six selector bytes encode indices 0..7 twice, including selectors crossing byte boundaries.
                [| 255uy; 0uy; 0x88uy; 0xC6uy; 0xFAuy; 0x88uy; 0xC6uy; 0xFAuy |],
                    Array.init 16 (fun i -> [| 255uy; 0uy; 218uy; 182uy; 145uy; 109uy; 72uy; 36uy |].[i % 8])
                [| 11uy; 240uy; 0x88uy; 0xC6uy; 0xFAuy; 0x88uy; 0xC6uy; 0xFAuy |],
                    Array.init 16 (fun i -> [| 11uy; 240uy; 56uy; 102uy; 148uy; 194uy; 0uy; 255uy |].[i % 8])
              |]
            | mode -> failwithf "Unexpected fixture format %A" mode

        let private block mode paletteIndex alphaIndex variedRows =
            let _, c0, c1, fourColors, midpoint = palettes.[paletteIndex]
            let alphaBytes, alpha = (alphaCases mode).[alphaIndex]
            let rows, selectors =
                if variedRows then
                    [| 0xE4uy; 0x1Buy; 0x4Euy; 0xB1uy |], [| 0; 1; 2; 3; 3; 2; 1; 0; 2; 3; 0; 1; 1; 0; 3; 2 |]
                else
                    Array.create 4 0xE4uy, Array.init 16 (fun i -> i % 4)
            let rgbBytes = Array.append [| byte c0; byte (c0 >>> 8); byte c1; byte (c1 >>> 8) |] rows
            let expected =
                selectors |> Array.mapi (fun i selector ->
                    if mode = CompressionMode.BC1 && c0 <= c1 then
                        match selector with
                        | 2 -> C4b(midpoint, 255uy)
                        | 3 -> C4b.Zero
                        | _ -> C4b(fourColors.[selector], 255uy)
                    else
                        C4b(fourColors.[selector], alpha.[i])
                )
            Array.append alphaBytes rgbBytes, expected

        let private layouts = ["packed"; "padded"; "planar"; "reversed rows"]

        let private check mode channels layout (offset : V2i) (size : V2i) (blocks : (byte[] * C4b[])[]) context =
            let blocksX = (offset.X + size.X + 3) / 4
            let blocksY = (offset.Y + size.Y + 3) / 4
            Expect.equal blocks.Length (blocksX * blocksY) "Handcrafted block count"
            let payload = blocks |> Array.collect fst
            let source = Array.create (payload.Length + 32) 0xD7uy
            System.Array.Copy(payload, 0, source, 16, payload.Length)
            let original = Array.copy source
            let dx, dy, dc =
                match layout with
                | "packed" -> channels, size.X * channels, 1
                | "padded" -> channels + 2, (size.X + 3) * (channels + 2) + 5, 1
                | "planar" -> 1, size.X + 3, (size.Y + 2) * (size.X + 3) + 7
                | "reversed rows" -> channels + 1, -((size.X + 3) * (channels + 1) + 5), 1
                | _ -> failwith "Unexpected fixture layout"
            let ex, ey, ec = (size.X - 1) * dx, (size.Y - 1) * dy, (channels - 1) * dc
            let origin = 32 - min 0 ex - min 0 ey - min 0 ec
            let length = origin + max 0 ex + max 0 ey + max 0 ec + 33
            let destination = Array.create length 0xCDuy
            let expected = Array.copy destination
            for y in 0 .. size.Y - 1 do
                for x in 0 .. size.X - 1 do
                    let sx, sy = x + offset.X, y + offset.Y
                    let _, colors = blocks.[(sy / 4) * blocksX + sx / 4]
                    let color = colors.[(sy % 4) * 4 + sx % 4]
                    for c in 0 .. channels - 1 do
                        expected.[origin + x * dx + y * dy + c * dc] <- color.[c]
            let info = VolumeInfo(int64 origin, V3l(size.X, size.Y, channels), V3l(dx, dy, dc))
            source |> NativePtr.pinArr (fun src ->
                destination |> NativePtr.pinArr (fun dst ->
                    BlockCompression.decode mode offset size (src.Address + 16n) dst.Address info
                )
            )
            Expect.equal source original $"{context}: source and its guards are unchanged"
            for i in 0 .. destination.Length - 1 do
                Expect.equal destination.[i] expected.[i]
                    $"{context}, {mode}, {layout}, channels={channels}, offset={offset}, size={size}, destination byte={i} (including guards)"

        let palette mode () =
            for paletteIndex in 0 .. palettes.Length - 1 do
                let name, c0, c1, _, _ = palettes.[paletteIndex]
                for alphaIndex in 0 .. (alphaCases mode).Length - 1 do
                    for channels in (if mode = CompressionMode.BC1 then [3; 4] else [4]) do
                        for layout in layouts do
                            let context = $"{name}, endpoints={c0}/{c1}, alpha case={alphaIndex}, color index bytes=0xE4"
                            check mode channels layout V2i.Zero (V2i(4, 4)) [| block mode paletteIndex alphaIndex false |] context

        let windows() =
            for mode in [CompressionMode.BC1; CompressionMode.BC2; CompressionMode.BC3] do
                for offset, size in [V2i.Zero, V2i(1, 1); V2i.Zero, V2i(3, 2); V2i(1, 1), V2i(2, 2);
                                     V2i(3, 3), V2i(1, 1); V2i.Zero, V2i(9, 7); V2i(1, 2), V2i(6, 5); V2i(3, 1), V2i(7, 7)] do
                    let count = ((offset.X + size.X + 3) / 4) * ((offset.Y + size.Y + 3) / 4)
                    let blocks = Array.init count (fun i -> block mode (i % palettes.Length) (i % (alphaCases mode).Length) true)
                    for channels in (if mode = CompressionMode.BC1 then [3; 4] else [4]) do
                        for layout in layouts do
                            check mode channels layout offset size blocks "Mixed handcrafted blocks with distinct selector rows"

    let tests (target: TestTarget) =
        [
            "Encoding.RGB endpoint tiny-block compatibility",  NativeEndpointEncoding.tinyBytes
            "Encoding.RGB endpoint block compatibility",       NativeEndpointEncoding.blockBytes
            "Encoding.RGB endpoint allocation",                NativeEndpointEncoding.allocation

            "Encoding.Chromatic endpoint variation",           EndpointEncoding.chromaticBlocks
            "Encoding.Partial and multiple chromatic blocks",  EndpointEncoding.partialAndMultipleBlocks
            "Encoding.Solid colors and grayscale",             EndpointEncoding.solidAndGrayscale
            "Encoding.Tiny blocks",                            EndpointEncoding.tinyBlocks
            "Encoding.Chromatic alpha controls",               EndpointEncoding.alpha

            "BC1 handcrafted palette and transparency",          Handcrafted.palette CompressionMode.BC1
            "BC2 handcrafted four-color and explicit alpha",     Handcrafted.palette CompressionMode.BC2
            "BC3 handcrafted four-color and interpolated alpha", Handcrafted.palette CompressionMode.BC3
            "Handcrafted partial blocks and guarded windows",    Handcrafted.windows

            "BC1 encode",           Cases.encodeBC1
            "BC1a encode",          Cases.encodeBC1a
            "BC1 mirror copy 1px",  Cases.mirrorCopyBC1 1
            "BC1 mirror copy 2px",  Cases.mirrorCopyBC1 2
            "BC1 mirror copy 3px",  Cases.mirrorCopyBC1 3
            "BC1 mirror copy 4px",  Cases.mirrorCopyBC1 4
            "BC1 mirror copy 20px", Cases.mirrorCopyBC1 20
            "BC1 mirror copy 21px", Cases.mirrorCopyBC1 21
            "BC1 mirror copy 22px", Cases.mirrorCopyBC1 22
            "BC1 mirror copy 23px", Cases.mirrorCopyBC1 23

            "BC2 encode",           Cases.encodeBC2
            "BC2 mirror copy 1px",  Cases.mirrorCopyBC2 1
            "BC2 mirror copy 2px",  Cases.mirrorCopyBC2 2
            "BC2 mirror copy 3px",  Cases.mirrorCopyBC2 3
            "BC2 mirror copy 4px",  Cases.mirrorCopyBC2 4
            "BC2 mirror copy 20px", Cases.mirrorCopyBC2 20
            "BC2 mirror copy 21px", Cases.mirrorCopyBC2 21
            "BC2 mirror copy 22px", Cases.mirrorCopyBC2 22
            "BC2 mirror copy 23px", Cases.mirrorCopyBC2 23

            "BC3 encode",           Cases.encodeBC3
            "BC3 mirror copy 1px",  Cases.mirrorCopyBC3 1
            "BC3 mirror copy 2px",  Cases.mirrorCopyBC3 2
            "BC3 mirror copy 3px",  Cases.mirrorCopyBC3 3
            "BC3 mirror copy 4px",  Cases.mirrorCopyBC3 4
            "BC3 mirror copy 20px", Cases.mirrorCopyBC3 20
            "BC3 mirror copy 21px", Cases.mirrorCopyBC3 21
            "BC3 mirror copy 22px", Cases.mirrorCopyBC3 22
            "BC3 mirror copy 23px", Cases.mirrorCopyBC3 23

            "BC4u encode",          Cases.encodeBC4u
            "BC4s encode",          Cases.encodeBC4s
            "BC4 mirror copy 1px",  Cases.mirrorCopyBC4 1
            "BC4 mirror copy 2px",  Cases.mirrorCopyBC4 2
            "BC4 mirror copy 3px",  Cases.mirrorCopyBC4 3
            "BC4 mirror copy 4px",  Cases.mirrorCopyBC4 4
            "BC4 mirror copy 20px", Cases.mirrorCopyBC4 20
            "BC4 mirror copy 21px", Cases.mirrorCopyBC4 21
            "BC4 mirror copy 22px", Cases.mirrorCopyBC4 22
            "BC4 mirror copy 23px", Cases.mirrorCopyBC4 23

            "BC5u encode",          Cases.encodeBC5u
            "BC5s encode",          Cases.encodeBC5s
            "BC5 mirror copy 1px",  Cases.mirrorCopyBC5 1
            "BC5 mirror copy 2px",  Cases.mirrorCopyBC5 2
            "BC5 mirror copy 3px",  Cases.mirrorCopyBC5 3
            "BC5 mirror copy 4px",  Cases.mirrorCopyBC5 4
            "BC5 mirror copy 20px", Cases.mirrorCopyBC5 20
            "BC5 mirror copy 21px", Cases.mirrorCopyBC5 21
            "BC5 mirror copy 22px", Cases.mirrorCopyBC5 22
            "BC5 mirror copy 23px", Cases.mirrorCopyBC5 23

            for mode, bytesPerBlock in Cases.modes do
                $"Layout.{mode}.4x4x1 blocks",                    Cases.blocks4x4x1 mode bytesPerBlock
                $"Layout.{mode}.1D and 2D compatibility",         Cases.compatibility mode bytesPerBlock
                $"Layout.{mode}.Representable large byte counts", Cases.representableLargeByteCounts mode bytesPerBlock

            "Layout.Uncompressed layout is unchanged", Cases.uncompressedLayoutUnchanged
            "Layout.Minimum block count is unchanged", Cases.minimumBlockCountUnchanged
        ]
        |> prepareCasesCpu "Compression" target