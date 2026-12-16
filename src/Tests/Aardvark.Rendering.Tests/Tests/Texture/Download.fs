namespace Aardvark.Rendering.Tests.Texture

open System
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Aardvark.SceneGraph
open FSharp.Data.Adaptive
open FSharp.Data.Adaptive.Operators
open Expecto

module TextureDownload =

    module Cases =

        let private texture2DWithFormatWithComparer<'T> (runtime : IRuntime)
                                                        (comparer : 'T -> 'T -> string-> unit)
                                                        (format : TextureFormat) (data : PixImage<'T>) =
            let texture = runtime.CreateTexture2D(data.Size, format, 1, 1)
            try
                runtime.Upload(texture, data)

                let result = runtime.Download(texture).ToPixImage<'T>()

                Expect.equal result.Size data.Size "Unexpected texture size"
                PixImage.compareWithComparer comparer V2i.Zero data result

            finally
                runtime.DeleteTexture(texture)

        let private texture2DWithFormat<'T when 'T : equality> (runtime : IRuntime) (format : TextureFormat) (data : PixImage<'T>) =
            texture2DWithFormatWithComparer runtime Expect.equal format data

        let inline private texture2DWithFormatNorm (runtime : IRuntime) (format : TextureFormat) (data : PixImage<'T>) =
            let comp a b = Expect.isLessThanOrEqual (abs (int64 a - int64 b)) 1L
            texture2DWithFormatWithComparer runtime comp format data

        let private texture2DWithFormat32f (runtime : IRuntime) (accuracy : Accuracy) (format : TextureFormat) (data : PixImage<float32>) =
            let comp a b = Expect.floatClose accuracy (float a) (float b)
            texture2DWithFormatWithComparer runtime comp format data

        let texture2Dr8 (runtime : IRuntime) =
            let data = PixImage.random8ui' Col.Format.Gray <| V2i(123, 321)
            data |> texture2DWithFormat runtime TextureFormat.R8

        let texture2Drgba8 (runtime : IRuntime) =
            let data = PixImage.random8ui <| V2i(256)
            data |> texture2DWithFormat runtime TextureFormat.Rgba8

        let texture2DSrgba8 (runtime : IRuntime) =
            let data = PixImage.random8ui <| V2i(256)
            data |> texture2DWithFormat runtime TextureFormat.Srgb8Alpha8

        let texture2Drgba16 (runtime : IRuntime) =
            let data = PixImage.random16ui <| V2i(256)
            data |> texture2DWithFormat runtime TextureFormat.Rgba16

        let texture2Drgba16snorm (runtime : IRuntime) =
            let data = PixImage.random16i <| V2i(256)
            data |> texture2DWithFormatNorm runtime TextureFormat.Rgba16Snorm

        let texture2Drgba32ui (runtime : IRuntime) =
            let data = PixImage.random32ui <| V2i(256)
            data |> texture2DWithFormat runtime TextureFormat.Rgba32ui

        let texture2Drgba32f (runtime : IRuntime) =
            let data = PixImage.random32f <| V2i(256)
            data |> texture2DWithFormat32f runtime Accuracy.veryHigh TextureFormat.Rgba32f

        let texture2DMultisampled (runtime : IRuntime) =
            let data = PixImage.random32f <| V2i(256)
            let size = data.Size
            let samples = 8

            let signature = runtime.CreateFramebufferSignature([DefaultSemantic.Colors, TextureFormat.Rgba32f], samples)
            let colorTexture = runtime.CreateTexture2D(size, TextureFormat.Rgba32f, 1, samples)
            let framebuffer = runtime.CreateFramebuffer(signature, [DefaultSemantic.Colors, colorTexture.GetOutputView()])

            let sampler =
                { SamplerState.Default with Filter = TextureFilter.MinMagPoint }

            use task =
                Sg.fullScreenQuad
                |> Sg.diffuseTexture' (data |> PixImage.toTexture false)
                |> Sg.samplerState' DefaultSemantic.DiffuseColorTexture sampler
                |> Sg.shader {
                    do! DefaultSurfaces.diffuseTexture
                }
                |> Sg.compile runtime signature

            try
                task.Run(RenderToken.Empty, framebuffer)
                let result = runtime.Download(colorTexture).AsPixImage<float32>()

                Expect.equal result.Size size "Unexpected texture size"

                // The resolve averages the samples with implementation-defined precision, so identical
                // samples may come back off by the last bits (seen on AMD with Mesa). Accuracy.medium allows that
                // while still catching misplaced or missing samples, which differ by far more.
                PixImage.compare32f V2i.Zero Accuracy.medium data result

            finally
                framebuffer.Dispose()
                runtime.DeleteTexture(colorTexture)
                signature.Dispose()

        let texture2DArrayMipmapped (runtime : IRuntime) =
            let count = 4
            let levels = 3
            let size = V2i(128)

            let data =
                Array.init count (fun index ->
                    let data = PixImage.random16ui <| V2i(256)

                    Array.init levels (fun level ->
                        let size = size / (1 <<< level)
                        data |> PixImage.resized size
                    )
                )

            let format = TextureFormat.ofPixFormat data.[0].[0].PixFormat TextureParams.None
            let t = runtime.CreateTexture2DArray(size, format, levels = levels, count = count)

            try
                data |> Array.iteri (fun index mipmaps ->
                    mipmaps |> Array.iteri (fun level img ->
                        t.Upload(img, level, index)
                    )
                )

                let result =
                    data |> Array.mapi (fun index mipmaps ->
                        mipmaps |> Array.mapi (fun level _ ->
                            runtime.Download(t, level, index).AsPixImage<uint16>()
                        )
                    )

                (data, result) ||> Array.iter2 (Array.iter2 (fun src dst ->
                        Expect.equal dst.Size src.Size "Unexpected texture size"
                        PixImage.compare V2i.Zero src dst
                    )
                )

            finally
                runtime.DeleteTexture(t)


        let private texture2DCompressed (expectedFormat : TextureFormat) (path : string) (window : Box2i option) (runtime : IRuntime) =
            let compressed = EmbeddedResource.getTexture TextureParams.WantMipMaps path

            use signature =
                runtime.CreateFramebufferSignature([
                    DefaultSemantic.Colors, TextureFormat.Rgba8
                ])

            let texture =
                runtime.PrepareTexture(compressed)

            let region =
                match window with
                | Some r -> r
                | None -> Box2i(V2i.Zero, texture.Size.XY)

            try
                Expect.equal texture.Dimension TextureDimension.Texture2D "unexpected dimension"
                Expect.equal texture.Count 1 "unexpected count"
                Expect.equal texture.Format expectedFormat "unexpected format"

                use task =
                    Sg.fullScreenQuad
                    |> Sg.diffuseTexture' texture
                    |> Sg.shader {
                        do! DefaultSurfaces.diffuseTexture
                    }
                    |> Sg.compile runtime signature

                let buffer = task |> RenderTask.renderToColor (~~texture.Size.XY)
                buffer.Acquire()

                try
                    let reference = buffer.GetValue().Download(region = region).AsPixImage<byte>()
                    let result = texture.Download(region = region).ToPixImage<byte>()

                    Expect.equal result.Size result.Size "image size mismatch"
                    PixImage.compareWithEpsilon 5uy V2i.Zero reference result

                finally
                    buffer.Release()

            finally
                runtime.DeleteTexture(texture)

        let texture2DCompressedBC1 (runtime : IRuntime) =
            runtime |> texture2DCompressed TextureFormat.CompressedRgbaS3tcDxt1 "data/bc1.dds" None

        let texture2DCompressedBC1Subwindow (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_get_texture_sub_image"]
            let window = Box2i.FromMinAndSize(V2i(3, 7), V2i(67, 31))
            runtime |> texture2DCompressed TextureFormat.CompressedRgbaS3tcDxt1 "data/bc1.dds" (Some window)


        let texture2DCompressedBC2 (runtime : IRuntime) =
            runtime |> texture2DCompressed TextureFormat.CompressedRgbaS3tcDxt3 "data/bc2.dds" None

        let texture2DCompressedBC2Subwindow (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_get_texture_sub_image"]
            let window = Box2i.FromMinAndSize(V2i(4, 16), V2i(64, 32))
            runtime |> texture2DCompressed TextureFormat.CompressedRgbaS3tcDxt3 "data/bc2.dds" (Some window)


        let texture2DCompressedBC3 (runtime : IRuntime) =
            runtime |> texture2DCompressed TextureFormat.CompressedRgbaS3tcDxt5 "data/bc3.dds" None

        let texture2DCompressedBC3Subwindow (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_get_texture_sub_image"]
            let window = Box2i.FromMinAndSize(V2i(0, 0), V2i(3, 2))
            runtime |> texture2DCompressed TextureFormat.CompressedRgbaS3tcDxt5 "data/bc3.dds" (Some window)


        let texture2DCompressedBC4u (runtime : IRuntime) =
            runtime |> texture2DCompressed TextureFormat.CompressedRedRgtc1 "data/bc4.dds" None

        let texture2DCompressedBC4uSubwindow (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_get_texture_sub_image"]
            let window = Box2i(V2i(40, 87), V2i(253, 128))
            runtime |> texture2DCompressed TextureFormat.CompressedRedRgtc1 "data/bc4.dds" (Some window)


        let texture2DCompressedBC5u (runtime : IRuntime) =
            runtime |> texture2DCompressed TextureFormat.CompressedRgRgtc2 "data/bc5.dds" None

        let texture2DCompressedBC5uSubwindow (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_get_texture_sub_image"]
            let window = Box2i(V2i(40, 87), V2i(251, 126))
            runtime |> texture2DCompressed TextureFormat.CompressedRgRgtc2 "data/bc5.dds" (Some window)

        // Downloads windows of a compressed texture whose size is not a multiple of the block size
        // and compares them with the same crop of the whole level. Both decode the same blocks, so
        // the results must match exactly. GL only accepts a partial block size in a dimension with
        // offset zero and the full size, so windows that reach a partial edge block from a non-zero
        // offset are the interesting case.
        let private texture2DCompressedPartialEdge (size : V2i) (windows : Box2i list) (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_get_texture_sub_image"]

            use texture = runtime.CreateTexture2D(size, TextureFormat.CompressedRgbaS3tcDxt5)
            runtime.Upload(texture, PixImage.random8ui size)

            let level = texture.Download().AsPixImage<uint8>()

            for window in windows do
                let result = texture.Download(region = window).AsPixImage<uint8>()
                Expect.equal result.Size window.Size $"Unexpected size (window = {window})"

                let reference = PixImage.cropped window level
                try PixImage.compare V2i.Zero reference result
                with error -> failtestf "window = %A: %s" window error.Message

        // The right edge is partial; the windows end there from non-zero offsets.
        let texture2DCompressedPartialRightEdge (runtime : IRuntime) =
            runtime |> texture2DCompressedPartialEdge (V2i(30, 24)) [
                Box2i.FromMinAndSize(V2i(8, 4), V2i(22, 12))
                Box2i.FromMinAndSize(V2i(5, 3), V2i(25, 9))
                Box2i.FromMinAndSize(V2i(28, 0), V2i(2, 24))
            ]

        // The bottom edge in GL coordinates is partial, which is the top of the image (y = 0)
        // after the flip; the windows start there and end above the bottom of the image.
        let texture2DCompressedPartialTopEdge (runtime : IRuntime) =
            runtime |> texture2DCompressedPartialEdge (V2i(24, 30)) [
                Box2i.FromMinAndSize(V2i(4, 0), V2i(12, 10))
                Box2i.FromMinAndSize(V2i(3, 0), V2i(17, 2))
            ]

        // Both edges are partial; windows reach both from non-zero offsets, or one of them.
        let texture2DCompressedPartialCorner (runtime : IRuntime) =
            runtime |> texture2DCompressedPartialEdge (V2i(30, 30)) [
                Box2i.FromMinAndSize(V2i(8, 0), V2i(22, 10))
                Box2i.FromMinAndSize(V2i(9, 0), V2i(21, 30))
                Box2i.FromMinAndSize(V2i(0, 0), V2i(30, 7))
            ]


        let textureCubeMipmapped (runtime : IRuntime) =
            let levels = 3
            let size = V2i(128)

            let data =
                CubeMap.init levels (fun side level ->
                    let data = PixImage.random16ui <| V2i(256)
                    let size = size / (1 <<< level)
                    data |> PixImage.resized size
                )

            let format = TextureFormat.ofPixFormat data.[CubeSide.PositiveX].PixFormat TextureParams.None
            let t = runtime.CreateTextureCube(size.X, format, levels = levels)

            try
                data |> CubeMap.iteri (fun side level img ->
                    t.Upload(img, level, int side)
                )

                let result =
                    data |> CubeMap.mapi (fun side level _ ->
                        runtime.Download(t, level, int side).AsPixImage<uint16>()
                    )

                (data, result) ||> CubeMap.iteri2 (fun side level src dst ->
                    Expect.equal dst.Size src.Size "Unexpected texture size"
                    PixImage.compare V2i.Zero src dst
                )

            finally
                runtime.DeleteTexture(t)

        let textureCubeArrayMipmapped (runtime : IRuntime) =
            let count = 2
            let levels = 3
            let size = V2i(128)

            let data =
                Array.init count (fun index ->
                    CubeMap.init levels (fun side level ->
                        let data = PixImage.random16ui <| V2i(256)
                        let size = size / (1 <<< level)
                        data |> PixImage.resized size
                    )
                )

            let format = TextureFormat.ofPixFormat data.[0].[CubeSide.PositiveX].PixFormat TextureParams.None
            let t = runtime.CreateTextureCubeArray(size.X, format, levels = levels, count = count)

            try
                data |> Array.iteri (fun index mipmaps ->
                    mipmaps |> CubeMap.iteri (fun side level img ->
                        t.Upload(img, level, index * 6 + int side)
                    )
                )

                let result =
                    data |> Array.mapi (fun index mipmaps ->
                        mipmaps |> CubeMap.mapi (fun side level _ ->
                            let slice = index * 6 + int side
                            runtime.Download(t, level, slice).AsPixImage<uint16>()
                        )
                    )

                (data, result) ||> Array.iter2 (CubeMap.iter2 (fun src dst ->
                        Expect.equal dst.Size src.Size "Unexpected texture size"
                        PixImage.compare V2i.Zero src dst
                    )
                )

            finally
                runtime.DeleteTexture(t)

        let texture2DSubwindow (runtime : IRuntime) =
            let size = V2i(128)
            let levels = 3

            let data =
                Array.init levels (fun level ->
                    let data = PixImage.random16ui <| V2i(256)
                    let size = size >>> level
                    data |> PixImage.resized size
                )

            let format = TextureFormat.ofPixFormat data.[0].PixFormat TextureParams.None
            let t = runtime.CreateTexture2D(size, format, levels = levels)

            try
                data |> Array.iteri (fun level img ->
                    t.Upload(img, level)
                )

                let level = 2
                let region = Box2i.FromMinAndSize(V2i(14, 18), V2i(10, 3))
                let result = runtime.Download(t, level = level, slice = 0, region = region).AsPixImage<uint16>()

                let reference = data.[level].SubImage(region)
                Expect.equal result.Size reference.Size "Unexpected texture size"
                PixImage.compare V2i.Zero reference result

            finally
                runtime.DeleteTexture(t)

        let textureCubeSubwindow (runtime : IRuntime) =
            let levels = 3
            let size = V2i(128)

            let data =
                CubeMap.init levels (fun side level ->
                    let data = PixImage.random16ui <| V2i(256)
                    let size = size / (1 <<< level)
                    data |> PixImage.resized size
                )

            let format = TextureFormat.ofPixFormat data.[CubeSide.PositiveX].PixFormat TextureParams.None
            let t = runtime.CreateTextureCube(size.X, format, levels = levels)

            try
                data |> CubeMap.iteri (fun side level img ->
                    t.Upload(img, level, int side)
                )

                let side = CubeSide.PositiveY
                let level = 1
                let region = Box2i.FromMinAndSize(V2i(14, 18), V2i(10, 3))
                let result = t.Download(level, int side, region).AsPixImage<uint16>()

                let reference = data.[side, level].SubImage(region)
                Expect.equal result.Size reference.Size "Unexpected texture size"
                PixImage.compare V2i.Zero reference result

            finally
                runtime.DeleteTexture(t)

        let textureCubeArraySubwindow (runtime : IRuntime) =
            let count = 2
            let levels = 3
            let size = V2i(128)

            let data =
                Array.init count (fun index ->
                    CubeMap.init levels (fun side level ->
                        let data = PixImage.random16ui <| V2i(256)
                        let size = size / (1 <<< level)
                        data |> PixImage.resized size
                    )
                )

            let format = TextureFormat.ofPixFormat data.[0].[CubeSide.PositiveX].PixFormat TextureParams.None
            let t = runtime.CreateTextureCubeArray(size.X, format, levels = levels, count = count)

            try
                data |> Array.iteri (fun index mipmaps ->
                    mipmaps |> CubeMap.iteri (fun side level img ->
                        t.Upload(img, level, index * 6 + int side)
                    )
                )

                let side = CubeSide.NegativeZ
                let index = 1
                let level = 2
                let region = Box2i.FromMinAndSize(V2i(14, 18), V2i(10, 3))
                let result = t.Download(level, index * 6 + int side, region).AsPixImage<uint16>()

                let reference = data.[index].[side, level].SubImage(region)
                Expect.equal result.Size reference.Size "Unexpected texture size"
                PixImage.compare V2i.Zero reference result

            finally
                runtime.DeleteTexture(t)

        let private renderToDepthStencil runtime format size f =
            let clear =
                clear {
                    depth 0.95
                    stencil 1
                }

            renderQuadToDepthStencil runtime format 1 clear size f

        let textureDepthComponent (format : TextureFormat) (runtime : IRuntime) =
            let size = V2i(256)

            let accuracy =
                match format with
                | TextureFormat.DepthComponent16 -> Accuracy.low
                | TextureFormat.DepthComponent24 -> Accuracy.medium
                | _ -> Accuracy.high

            renderToDepthStencil runtime format size (fun buffer ->
                let depthResult = runtime.DownloadDepth(buffer)
                Expect.validDepthResult depthResult accuracy size 0.5 0.95
            )

        let textureDepthComponent16 = textureDepthComponent TextureFormat.DepthComponent16
        let textureDepthComponent24 = textureDepthComponent TextureFormat.DepthComponent24
        let textureDepthComponent32 = textureDepthComponent TextureFormat.DepthComponent32
        let textureDepthComponent32f = textureDepthComponent TextureFormat.DepthComponent32f

        let textureDepthStencil (format : TextureFormat) (runtime : IRuntime) =
            let size = V2i(256)

            let accuracy =
                match format with
                | TextureFormat.Depth24Stencil8 -> Accuracy.medium
                | _ -> Accuracy.high

            renderToDepthStencil runtime format size (fun buffer ->
                let depthResult = runtime.DownloadDepth(buffer)
                Expect.validDepthResult depthResult accuracy size 0.5 0.95

                let stencilResult = runtime.DownloadStencil(buffer)
                Expect.validStencilResult stencilResult size 1 3
            )

        let textureDepth24Stencil8 = textureDepthStencil TextureFormat.Depth24Stencil8
        let textureDepth32fStencil8 = textureDepthStencil TextureFormat.Depth32fStencil8

        let textureStencilIndex8 (runtime : IRuntime) =
            runtime |> requireExtensionGL ["GL_ARB_texture_stencil8"]
            let size = V2i(256)

            renderToDepthStencil runtime TextureFormat.StencilIndex8 size (fun buffer ->
                let stencilResult = runtime.DownloadStencil(buffer)
                Expect.validStencilResult stencilResult size 1 3
            )

        let private expectSameValues (expected : Matrix<'T>) (actual : Matrix<'T>) (message : string) =
            Expect.equal actual.Size expected.Size $"{message}: unexpected size"

            let mutable mismatches = 0
            for y = 0 to int expected.SY - 1 do
                for x = 0 to int expected.SX - 1 do
                    if actual.[x, y] <> expected.[x, y] then
                        mismatches <- mismatches + 1

            Expect.equal mismatches 0 $"{message}: values differ"

        // Stencil values are 8 bit, but the whole int element of the target must be written,
        // not just its low byte.
        let stencilOverwritesTarget (format : TextureFormat) (runtime : IRuntime) =
            if format = TextureFormat.StencilIndex8 then
                runtime |> requireExtensionGL ["GL_ARB_texture_stencil8"]

            let size = V2i(256)

            renderToDepthStencil runtime format size (fun buffer ->
                let expected = runtime.DownloadStencil(buffer)

                // Start with every byte set, so a download that only writes the low byte of
                // each element leaves large negative values behind.
                let result = Matrix<int>(size)
                result.SetByIndex(fun _ -> -1) |> ignore
                runtime.DownloadStencil(buffer, result)

                Expect.validStencilResult result size 1 3
                expectSameValues expected result "Pre-filled matrix"
            )

        // The general download routes depth and depth-stencil textures to DownloadDepth, so both
        // must give the same data, for the whole texture and for a region.
        let generalDepth (format : TextureFormat) (runtime : IRuntime) =
            let size = V2i(256)
            let region = Box2i.FromMinAndSize(V2i(17, 33), V2i(100, 70))

            renderToDepthStencil runtime format size (fun buffer ->
                let expected = runtime.DownloadDepth(buffer)
                let result = runtime.Download(buffer).AsPixImage<float32>()
                expectSameValues expected (result.GetChannel(0L)) "Whole texture"

                let expected = runtime.DownloadDepth(buffer, region = region)
                let result = runtime.Download(buffer, region = region).AsPixImage<float32>()
                expectSameValues expected (result.GetChannel(0L)) "Region"
            )

        // Stencil textures route to DownloadStencil, and so does the stencil aspect of a
        // depth-stencil texture when requested explicitly.
        let generalStencil (format : TextureFormat) (runtime : IRuntime) =
            if format = TextureFormat.StencilIndex8 then
                runtime |> requireExtensionGL ["GL_ARB_texture_stencil8"]

            let size = V2i(256)

            renderToDepthStencil runtime format size (fun buffer ->
                let expected = runtime.DownloadStencil(buffer)
                let result = PixImage<int>(Col.Format.Gray, size)
                runtime.Download(buffer.[TextureAspect.Stencil, 0, 0], result :> PixImage)
                expectSameValues expected (result.GetChannel(0L)) "Stencil aspect"

                if format = TextureFormat.StencilIndex8 then
                    let result = runtime.Download(buffer).AsPixImage<int>()
                    expectSameValues expected (result.GetChannel(0L)) "Whole texture"
            )

        // Depth data is only available as float32 Gray, stencil data as int32 Gray, and only
        // aspects of the texture format can be downloaded.
        let generalDepthStencilRejected (runtime : IRuntime) =
            let size = V2i(16)

            renderToDepthStencil runtime TextureFormat.Depth24Stencil8 size (fun buffer ->
                for format in [ PixFormat.UShortGray; PixFormat.UIntGray; PixFormat.ByteGray; PixFormat(typeof<float32>, Col.Format.RGBA) ] do
                    Expect.throwsT<ArgumentException> (fun () -> runtime.Download(buffer, format) |> ignore)
                        $"Expected depth download as {format} to fail"

                let stencil = PixImage<uint8>(Col.Format.Gray, size) :> PixImage
                Expect.throwsT<ArgumentException> (fun () -> runtime.Download(buffer.[TextureAspect.Stencil, 0, 0], stencil))
                    "Expected stencil download as uint8 to fail"

                let color = PixImage<float32>(Col.Format.Gray, size) :> PixImage
                Expect.throwsT<ArgumentException> (fun () -> runtime.Download(buffer.[TextureAspect.Color, 0, 0], color))
                    "Expected color download from a depth-stencil texture to fail"
            )

            renderToDepthStencil runtime TextureFormat.DepthComponent32f size (fun buffer ->
                let stencil = PixImage<int>(Col.Format.Gray, size) :> PixImage
                Expect.throwsT<ArgumentException> (fun () -> runtime.Download(buffer.[TextureAspect.Stencil, 0, 0], stencil))
                    "Expected stencil download from a depth texture to fail"
            )

        let windowValidation (runtime : IRuntime) =
            use texture = runtime.CreateTexture3D(V3i(8, 9, 10), TextureFormat.Rgba8, levels = 2)
            // Use a fixed target buffer: an allocating region overload could allocate before validation.
            let result = PixVolume<byte>(Col.Format.RGBA, V3i(2))

            for level in [0; 1] do
                let limit = texture.GetSize(level)
                for axis in [V3i.IOO; V3i.OIO; V3i.OOI] do
                    let windows =
                        [ -axis, V3i.III, "offset cannot be negative"
                          V3i.Zero, V3i.III - axis, "window size must be greater than 0"
                          V3i.Zero, V3i.III - 2 * axis, "window size must be greater than 0"
                          limit * axis, V3i.III, "exceeds size of texture level"
                          V3i.Zero, V3i.III + limit * axis, "exceeds size of texture level"
                          Int32.MaxValue * axis, V3i.III + axis, "exceeds size of texture level"
                          2 * axis, V3i.III + (Int32.MaxValue - 1) * axis, "exceeds size of texture level" ]

                    for offset, size, message in windows do
                        let download() = runtime.Download(texture, result, level = level, offset = offset, size = size)
                        try download |> shouldThrowArgExn message
                        with error -> failtestf "level = %d, offset = %A, size = %A: %O" level offset size error

        let argumentsOutOfRange (runtime : IRuntime) =
            let createAndDownload (dimension : TextureDimension) (levels : int) (level : int) (slice : int) (region : Box2i) () =
                let size =
                    match dimension with
                    | TextureDimension.Texture1D -> V3i(128, 1, 1)
                    | TextureDimension.Texture2D -> V3i(128, 128, 1)
                    | TextureDimension.Texture3D -> V3i(128)
                    | _                          -> V3i(128, 128, 1)

                let t = runtime.CreateTexture(size, dimension, TextureFormat.Rgba32f, levels, 1)
                try
                    t.Download(level, slice, region) |> ignore
                finally
                    runtime.DeleteTexture(t)

            let full = Box2i.Infinite
            let window m s = Box2i.FromMinAndSize(m, s)
            let neg = window V2i.NN V2i.One

            createAndDownload TextureDimension.Texture2D  4 -1  0  full   |> shouldThrowArgExn "level cannot be negative"
            createAndDownload TextureDimension.Texture2D  4  4  0  full   |> shouldThrowArgExn "cannot access texture level"
            createAndDownload TextureDimension.Texture2D  4  2  0  neg    |> shouldThrowArgExn "offset cannot be negative"
            createAndDownload TextureDimension.Texture2D  4  2  0  (window (V2i(8)) (V2i(25, 1))) |> shouldThrowArgExn "exceeds size"

            createAndDownload TextureDimension.TextureCube  4 -1  2  full |> shouldThrowArgExn "level cannot be negative"
            createAndDownload TextureDimension.TextureCube  4  4  2  full |> shouldThrowArgExn "cannot access texture level"
            createAndDownload TextureDimension.TextureCube  4  2 -1  full |> shouldThrowArgExn "slice cannot be negative"
            createAndDownload TextureDimension.TextureCube  4  2  6  full |> shouldThrowArgExn "cannot access texture slice"
            createAndDownload TextureDimension.TextureCube  4  2  3  neg  |> shouldThrowArgExn "offset cannot be negative"
            createAndDownload TextureDimension.TextureCube  4  2  3  (window (V2i(8)) (V2i(25, 1))) |> shouldThrowArgExn "exceeds size"

    let tests (target: TestTarget) =
        [
            "2D r8",                  Cases.texture2Dr8
            "2D rgba8",               Cases.texture2Drgba8
            "2D Srgba8",              Cases.texture2DSrgba8
            "2D rgba16",              Cases.texture2Drgba16
            "2D rgba16snorm",         Cases.texture2Drgba16snorm
            "2D rgba32ui",            Cases.texture2Drgba32ui
            "2D rgba32f",             Cases.texture2Drgba32f
            "2D multisampled",        Cases.texture2DMultisampled
            "2D level subwindow",     Cases.texture2DSubwindow
            "2D array mipmapped",     Cases.texture2DArrayMipmapped

            "2D compressed BC1",                Cases.texture2DCompressedBC1
            "2D compressed BC1 subwindow",      Cases.texture2DCompressedBC1Subwindow
            "2D compressed BC2",                Cases.texture2DCompressedBC2
            "2D compressed BC2 subwindow",      Cases.texture2DCompressedBC2Subwindow
            "2D compressed BC3",                Cases.texture2DCompressedBC3
            "2D compressed BC3 subwindow",      Cases.texture2DCompressedBC3Subwindow
            "2D compressed BC4u",               Cases.texture2DCompressedBC4u
            "2D compressed BC4u subwindow",     Cases.texture2DCompressedBC4uSubwindow
            "2D compressed BC5u",               Cases.texture2DCompressedBC5u
            "2D compressed BC5u subwindow",     Cases.texture2DCompressedBC5uSubwindow
            "2D compressed partial right edge", Cases.texture2DCompressedPartialRightEdge
            "2D compressed partial top edge",   Cases.texture2DCompressedPartialTopEdge
            "2D compressed partial corner",     Cases.texture2DCompressedPartialCorner

            "Cube mipmapped",         Cases.textureCubeMipmapped
            "Cube array mipmapped",   Cases.textureCubeArrayMipmapped
            "Cube subwindow",         Cases.textureCubeSubwindow
            "Cube array subwindow",   Cases.textureCubeArraySubwindow

            "DepthComponent16",         Cases.textureDepthComponent16
            "DepthComponent24",         Cases.textureDepthComponent24
            "DepthComponent32",         Cases.textureDepthComponent32
            "DepthComponent32f",        Cases.textureDepthComponent32f
            "Depth24Stencil8",          Cases.textureDepth24Stencil8
            "Depth32fStencil8",         Cases.textureDepth32fStencil8
            "StencilIndex8",            Cases.textureStencilIndex8

            "Stencil overwrites target Depth24Stencil8",  Cases.stencilOverwritesTarget TextureFormat.Depth24Stencil8
            "Stencil overwrites target Depth32fStencil8", Cases.stencilOverwritesTarget TextureFormat.Depth32fStencil8
            "Stencil overwrites target StencilIndex8",    Cases.stencilOverwritesTarget TextureFormat.StencilIndex8

            "DepthComponent16 (PixImage)",          Cases.generalDepth TextureFormat.DepthComponent16
            "DepthComponent24 (PixImage)",          Cases.generalDepth TextureFormat.DepthComponent24
            "DepthComponent32 (PixImage)",          Cases.generalDepth TextureFormat.DepthComponent32
            "DepthComponent32f (PixImage)",         Cases.generalDepth TextureFormat.DepthComponent32f
            "Depth24Stencil8 depth (PixImage)",     Cases.generalDepth TextureFormat.Depth24Stencil8
            "Depth32fStencil8 depth (PixImage)",    Cases.generalDepth TextureFormat.Depth32fStencil8
            "Depth24Stencil8 stencil (PixImage)",   Cases.generalStencil TextureFormat.Depth24Stencil8
            "Depth32fStencil8 stencil (PixImage)",  Cases.generalStencil TextureFormat.Depth32fStencil8
            "StencilIndex8 (PixImage)",             Cases.generalStencil TextureFormat.StencilIndex8
            "Depth-stencil rejected (PixImage)",    Cases.generalDepthStencilRejected

            "Arguments out of range",   Cases.argumentsOutOfRange
            "Volume window validation", Cases.windowValidation
        ]
        |> prepareCasesGpu "Download" target