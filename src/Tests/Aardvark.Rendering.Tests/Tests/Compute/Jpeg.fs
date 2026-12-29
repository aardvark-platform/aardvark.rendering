namespace Aardvark.Rendering.Tests.Compute

open Aardvark.Base
open Aardvark.GPGPU
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open System.IO
open Expecto

module ComputeJpeg =

    module Cases =

        let quantizationBytes () =
            for quality in [1.0 .. 100.0] @ [0.0; 17.5; 19.5; 23.75; 49.5; 50.5; 100.5] do
                let q = Quantization.ofQuality quality
                let table = Quantization.toTable q
                Expect.equal (q.luminance.Length, q.chroma.Length, table.Length) (64, 64, 64) $"quality={quality}"

                for i = 0 to 63 do
                    let y, c = q.luminance.[i], q.chroma.[i]
                    let context = $"quality={quality}, index={i}, luminance={y}, chroma={c}"
                    Expect.isTrue (y > 0 && c > 0) context
                    Expect.equal (int (byte y), int (byte c)) (y, c) context
                    Expect.equal table.[i] (V4i(y, c, c, 0)) context

        let qualityScaling () =
            // Smallest and largest entries in each base table, including half-step rounding at quality 75.
            let cases = [
                -1.0, (255, 255, 255, 255)
                17.0, (29, 255, 50, 255)
                19.5, (26, 255, 44, 254)
                23.75, (21, 255, 36, 208)
                24.0, (21, 252, 35, 206)
                50.0, (10, 121, 17, 99)
                75.0, (5, 61, 9, 50)
                100.0, (1, 1, 1, 1)
                101.0, (1, 1, 1, 1)
            ]
            for quality, expected in cases do
                let q = Quantization.ofQuality quality
                let actual = q.luminance.[2], q.luminance.[53], q.chroma.[0], q.chroma.[4]
                Expect.equal actual expected $"quality={quality}"

        let compress (runtime : IRuntime) =
            let input = EmbeddedResource.loadPixImage<uint8> "data/rgb.png"
            use inputTexture = runtime.PrepareTexture(PixTexture2d input)

            use jpeg = new JpegCompressor(runtime)
            use jpegInst = jpeg.NewInstance(input.Size, Quantization.photoshop90)

            let compressed = jpegInst.Compress(inputTexture.[TextureAspect.Color, 0, 0])
            use compressedStream = new MemoryStream(compressed)

            let output = (PixImage.Load compressedStream).AsPixImage<uint8>()

            let psnr = PixImage.peakSignalToNoiseRatio input output
            let rmse = PixImage.rootMeanSquaredError input output

            Expect.isGreaterThan psnr 50.0 "Bad peak-signal-to-noise ratio"
            Expect.isLessThan rmse 1.0 "Bad root-mean-square error"

    let tests (target: TestTarget) =
        if target = TestTarget.Cpu then
            [
                "Quantization bytes match encoder values", Cases.quantizationBytes
                "Quality scaling and rounding",            Cases.qualityScaling
            ]
            |> prepareCasesCpu "Jpeg" target
        else
            ["Compress", Cases.compress]
            |> prepareCasesCompute "Jpeg" target