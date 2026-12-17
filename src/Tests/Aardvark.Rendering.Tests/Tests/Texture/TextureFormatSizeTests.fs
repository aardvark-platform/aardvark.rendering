namespace Aardvark.Rendering.Tests.Texture

open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Expecto

module TextureFormatSize =

    module private Cases =

        let private sizes (format : TextureFormat) =
            TextureFormat.pixelSizeInBits format,
            TextureFormat.pixelSizeInBytes format,
            format.PixelSizeInBits,
            format.PixelSizeInBytes

        let r16f() =
            Expect.equal (sizes TextureFormat.R16f) (16, 2, 16, 2)
                "R16f: module and extension helpers must report 16 bits and two bytes"

        let neighboringFormats() =
            for format, bits in [TextureFormat.Rg16f, 32; TextureFormat.Rgb16f, 48; TextureFormat.Rgba16f, 64; TextureFormat.R32f, 32; TextureFormat.R16, 16] do
                Expect.equal (sizes format) (bits, bits / 8, bits, bits / 8)
                    $"format={format}: module and extension bit/byte helpers retain their widths"

        let halfFloatConsistency() =
            for color, channels, expected in [
                Col.Format.Gray, 1, TextureFormat.R16f
                Col.Format.RG, 2, TextureFormat.Rg16f
                Col.Format.RGB, 3, TextureFormat.Rgb16f
                Col.Format.RGBA, 4, TextureFormat.Rgba16f
            ] do
                let pixel = PixFormat(typeof<float16>, color)
                let context = $"pixel={pixel}, channels={channels}, texture={expected}"
                Expect.equal (PixFormat.channelSize pixel, pixel.ChannelSize) (2, 2) (context + ": half-float channel bytes")
                Expect.equal (PixFormat.pixelSizeInBytes pixel, pixel.PixelSize) (2 * channels, 2 * channels) (context + ": CPU pixel bytes")
                let selected = [for flags in 0 .. 7 -> TextureFormat.ofPixFormat pixel (enum<TextureParams> flags)]
                Expect.equal selected (List.replicate 8 expected) (context + ": all mipmap/sRGB/compression flag combinations retain the selected format")
                let widths = selected |> List.map sizes
                Expect.equal widths (List.replicate 8 (16 * channels, 2 * channels, 16 * channels, 2 * channels))
                    (context + ": selected texture widths agree with half-float pixel storage for every flag combination")

    let tests (target : TestTarget) =
        [
            "R16f bit and byte helpers",       Cases.r16f
            "neighboring format widths",      Cases.neighboringFormats
            "half-float pixel consistency",   Cases.halfFloatConsistency
        ]
        |> prepareCasesCpu "Texture format size" target
