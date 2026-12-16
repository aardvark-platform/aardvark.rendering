namespace Aardvark.Rendering.Vulkan

open System
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Vulkan
open Microsoft.FSharp.NativeInterop

#nowarn "9"

// ===========================================================================================
// Format Conversions
// ===========================================================================================

[<AutoOpen>]
module ``Image Format Extensions`` =

    module internal VkFormat =
        let supportsFeature (device : Device) (feature : VkFormatFeatureFlags) (format : VkFormat) =
            let features = device.PhysicalDevice.GetImageFormatFeatures(format)
            features.HasFlag feature

        let supportsLinearBlit (device : Device) (format : VkFormat) =
            if VkFormat.hasDepth format || VkFormat.hasStencil format then
                false
            else
                format |> supportsFeature device VkFormatFeatureFlags.SampledImageFilterLinearBit

        let supportsMipmapGeneration (device : Device) (format : VkFormat) =
            format |> supportsFeature device (VkFormatFeatureFlags.BlitSrcBit ||| VkFormatFeatureFlags.BlitDstBit)

    module internal TextureFormat =
        let supportsMipmapGeneration (device : Device) (format : TextureFormat) =
            format |> VkFormat.ofTextureFormat |> VkFormat.supportsMipmapGeneration device

    module VkImageType =
        let ofTextureDimension =
            LookupTable.lookup [
                TextureDimension.Texture1D, VkImageType.D1d
                TextureDimension.Texture2D, VkImageType.D2d
                TextureDimension.Texture3D, VkImageType.D3d
                TextureDimension.TextureCube, VkImageType.D2d
            ]

    module VkIndexType =
        let ofType =
            let lookup =
                LookupTable.tryLookupV [
                    typeof<int16>, VkIndexType.Uint16
                    typeof<uint16>, VkIndexType.Uint16
                    typeof<int32>, VkIndexType.Uint32
                    typeof<uint32>, VkIndexType.Uint32
                ]

            fun (t : Type) ->
                match lookup t with
                | ValueSome it -> it
                | _ -> failf "unsupported index type '%A'" t

    type Device with

        member x.GetSupportedFormat(tiling : VkImageTiling, fmt : PixFormat, t : TextureParams) =
            let retry f = x.GetSupportedFormat(tiling, PixFormat(fmt.Type, f), t)

            match fmt.Format with
            | Col.Format.BGR    -> retry Col.Format.RGB
            | Col.Format.BGRA   -> retry Col.Format.RGBA
            | Col.Format.BGRP   -> retry Col.Format.RGBP
            | _ ->
                let test = VkFormat.ofPixFormat fmt t
                let features = x.PhysicalDevice.GetImageFormatFeatures(test, tiling)

                if features <> VkFormatFeatureFlags.None then
                    test
                else
                    match fmt.Format with
                    | Col.Format.BW         -> retry Col.Format.Gray
                    | Col.Format.Alpha      -> retry Col.Format.Gray
                    | Col.Format.Gray       -> retry Col.Format.RG
                    | Col.Format.RG         -> retry Col.Format.RGB
                    | Col.Format.GrayAlpha  -> retry Col.Format.RGB
                    | Col.Format.RGB        -> retry Col.Format.RGBA
                    | _ ->
                        failf "bad format"


// ===========================================================================================
// Image Resource Type
// ===========================================================================================

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module VkImageAspectFlags =
    let ofTextureAspect (a : TextureAspect) =
        a |> int |> unbox<VkImageAspectFlags>

    let toTextureAspect (a : VkImageAspectFlags) =
        a |> int |> unbox<TextureAspect>

[<Struct; RequireQualifiedAccess>]
type ImageExport =
    | Disable
    | Enable of preferArray: bool
    member inline this.IsEnabled = this <> Disable

type Image =
    class
        inherit Resource<VkImage>

        val public Size : V3i
        val public MipMapLevels : int
        val public Layers : int
        val public Samples : int
        val public Dimension : TextureDimension
        val public Format : VkFormat
        val public Usage : VkImageUsageFlags
        val public Memory : DevicePtr
        val public PeerHandles : VkImage[]
        val public SamplerLayout : VkImageLayout
        val mutable private name : string

        // ISSUE: This is not safe, generally it's not possible to track the layout
        val mutable public Layout : VkImageLayout

        abstract member Name : string with get, set
        default x.Name
            with get() = x.name
            and set name =
                x.name <- name
                x.Device.SetObjectName(VkObjectType.Image, x.Handle.Handle, name)

        override x.Destroy() =
            if x.Device.Handle <> 0n && x.Handle.IsValid then
                VkRaw.vkDestroyImage(x.Device.Handle, x.Handle, NativePtr.zero)
                for i = 0 to x.PeerHandles.Length - 1 do
                    VkRaw.vkDestroyImage(x.Device.Handle, x.PeerHandles.[i], NativePtr.zero)
                    x.PeerHandles.[i] <- VkImage.Null
                x.Memory.Dispose()
                x.Handle <- VkImage.Null

        member x.Count =
            match x.Dimension with
            | TextureDimension.TextureCube -> x.Layers / 6
            | _ -> x.Layers

        member x.TextureFormat =
            VkFormat.toTextureFormat x.Format

        interface ITexture with
            member x.WantMipMaps = x.MipMapLevels > 1

        interface IBackendTexture with
            member x.Runtime = x.Device.Runtime :> ITextureRuntime
            member x.Handle = x.Handle.Handle
            member x.Count = x.Count
            member x.Dimension = x.Dimension
            member x.Format = x.TextureFormat
            member x.MipMapLevels = x.MipMapLevels
            member x.Samples = x.Samples
            member x.Size = x.Size
            member x.Name with get() = x.Name and set name = x.Name <- name

        interface IRenderbuffer with
            member x.Runtime = x.Device.Runtime :> ITextureRuntime
            member x.Size = x.Size.XY
            member x.Samples = x.Samples
            member x.Format = x.TextureFormat
            member x.Handle = x.Handle.Handle
            member x.Name with get() = x.Name and set name = x.Name <- name

        interface IDisposable with
            member x.Dispose() = x.Dispose()

        member x.IsNull = x.Handle.IsNull

        member x.Item with get(aspect : TextureAspect) = ImageSubresourceRange(x, aspect, 0, x.MipMapLevels, 0, x.Layers)
        member x.Item with get(aspect : TextureAspect, level : int) = ImageSubresourceLayers(x, aspect, level, 0, x.Layers)
        member x.Item with get(aspect : TextureAspect, level : int, slice : int) = ImageSubresource(x, aspect, level, slice)

        member x.GetSlice(aspect : TextureAspect, minLevel : Option<int>, maxLevel : Option<int>, minSlice : Option<int>, maxSlice : Option<int>) =
            x.[aspect].GetSlice(minLevel, maxLevel, minSlice, maxSlice)

        member x.GetSlice(aspect : TextureAspect, minLevel : Option<int>, maxLevel : Option<int>, slice : int) =
            x.[aspect].GetSlice(minLevel, maxLevel, slice)

        member x.GetSlice(aspect : TextureAspect, level : int, minSlice : Option<int>, maxSlice : Option<int>) =
            x.[aspect].GetSlice(level, minSlice, maxSlice)

        override x.ToString() =
            sprintf "0x%08X" x.Handle.Handle

        internal new (device: Device, handle: VkImage, size: V3i, levels: int, layers: int, samples: int,
                      dimension: TextureDimension, format: VkFormat, usage: VkImageUsageFlags, memory: DevicePtr, layout: VkImageLayout,
                      samplerLayout, peerHandles, name) =
            {
                inherit Resource<_>(device, handle);
                Size = size; MipMapLevels = levels; Layers = layers; Samples = samples
                Dimension = dimension; Format = format; Usage = usage; Memory = memory; Layout = layout
                SamplerLayout = samplerLayout; PeerHandles = peerHandles; name = name
            }

        internal new (other: Image) =
            new Image(
                other.Device, other.Handle,other.Size, other.MipMapLevels, other.Layers, other.Samples,
                other.Dimension, other.Format, other.Usage, other.Memory, other.Layout, other.SamplerLayout,
                other.PeerHandles, other.Name
            )

        new (device: Device, handle: VkImage, size: V3i, levels: int, layers: int, samples: int,
             dimension: TextureDimension, format: VkFormat, usage: VkImageUsageFlags, memory: DevicePtr, layout: VkImageLayout,
             [<Optional; DefaultParameterValue(VkImageLayout.ShaderReadOnlyOptimal)>] samplerLayout: VkImageLayout,
             [<Optional; DefaultParameterValue(null : VkImage[])>] peerHandles: VkImage[]) =
            let peerHandles = if isNull peerHandles then [||] else peerHandles
            new Image(
                device, handle, size, levels, layers, samples, dimension, format, usage,
                memory, layout, samplerLayout, peerHandles, null
            )
    end

and internal ExportedImage =
    class
        inherit Image
        val public PreferArray : bool
        val public ExternalMemory : ExternalMemory

        member x.IsArray =
            x.Count > 1 || x.PreferArray

        interface IExportedBackendTexture with
            member x.IsArray = x.IsArray
            member x.Memory = x.ExternalMemory

        new(device, handle, size, levels, layers, samples, dimension, format, usage, preferArray, memory: DevicePtr, layout,
            [<Optional; DefaultParameterValue(VkImageLayout.ShaderReadOnlyOptimal)>] samplerLayout : VkImageLayout,
            [<Optional; DefaultParameterValue(null : VkImage[])>] peerHandles : VkImage[]) =

            let externalMemory =
                { Block  = memory.ExternalBlock
                  Offset = memory.Offset
                  Size   = memory.Size }

            {
                inherit Image(device, handle, size, levels, layers, samples, dimension, format, usage, memory, layout, samplerLayout, peerHandles)
                PreferArray = preferArray
                ExternalMemory = externalMemory
            }

    end

and ImageSubresourceRange(image : Image, aspect : TextureAspect, baseLevel : int, levelCount : int, baseSlice : int, sliceCount : int) =
    let maxSize =
        if baseLevel = 0 then
            image.Size
        else
            let imageSize = image.Size
            let divisor = 1 <<< baseLevel
            V3i(
                max 1 (imageSize.X / divisor),
                max 1 (imageSize.Y / divisor),
                max 1 (imageSize.Z / divisor)
            )

    let flags =
        VkImageAspectFlags.ofTextureAspect aspect

    member x.VkImageAspectFlags = flags

    member x.VkImageSubresourceRange =
        VkImageSubresourceRange(
            flags,
            uint32 baseLevel,
            uint32 levelCount,
            uint32 baseSlice,
            uint32 sliceCount
        )

    member x.Aspect = aspect
    member x.Image = image

    member x.BaseLevel = baseLevel
    member x.LevelCount = levelCount
    member x.BaseSlice = baseSlice
    member x.SliceCount = sliceCount

    member x.MaxSize = maxSize

    member x.GetSlice(minLevel : Option<int>, maxLevel : Option<int>, minSlice : Option<int>, maxSlice : Option<int>) =
        let levelTop = levelCount - 1
        let sliceTop = sliceCount - 1
        let minLevel = defaultArg minLevel 0            |> clamp 0 levelTop
        let maxLevel = defaultArg maxLevel levelTop     |> clamp minLevel levelTop
        let minSlice = defaultArg minSlice 0            |> clamp 0 sliceTop
        let maxSlice = defaultArg maxSlice sliceTop     |> clamp minSlice sliceTop
        ImageSubresourceRange(image, aspect, baseLevel + minLevel, 1 + maxLevel - minLevel, baseSlice + minSlice, 1 + maxSlice - minSlice)

    member x.GetSlice(level : int, minSlice : Option<int>, maxSlice : Option<int>) =
        let sliceTop = sliceCount - 1
        let minSlice = defaultArg minSlice 0            |> clamp 0 sliceTop
        let maxSlice = defaultArg maxSlice sliceTop     |> clamp minSlice sliceTop
        ImageSubresourceLayers(image, aspect, baseLevel + level, baseSlice + minSlice, 1 + maxSlice - minSlice)

    member x.GetSlice(minLevel : Option<int>, maxLevel : Option<int>, slice : int) =
        let levelTop = levelCount - 1
        let minLevel = defaultArg minLevel 0            |> clamp 0 levelTop
        let maxLevel = defaultArg maxLevel levelTop     |> clamp minLevel levelTop
        ImageSubresourceLevels(image, aspect, baseLevel + minLevel, 1 + maxLevel - minLevel, baseSlice + slice)

    member x.Item with get(level : int, slice : int) = ImageSubresource(image, aspect, baseLevel + level, baseSlice + slice)

    override x.ToString() =
        let minLevel = baseLevel
        let maxLevel = minLevel + levelCount - 1
        let minSlice = baseSlice
        let maxSlice = minSlice + sliceCount - 1
        match (minLevel = maxLevel), (minSlice = maxSlice) with
            | true,     true    -> sprintf "%A[%A, %d, %d]" image aspect minLevel minSlice
            | true,     false   -> sprintf "%A[%A, %d, %d..%d]" image aspect minLevel minSlice maxSlice
            | false,    true    -> sprintf "%A[%A, %d..%d, %d]" image aspect minLevel maxLevel minSlice
            | false,    false   -> sprintf "%A[%A, %d..%d, %d..%d]" image aspect minLevel maxLevel minSlice maxSlice


and ImageSubresourceLayers(image : Image, aspect : TextureAspect, level : int, baseSlice : int, sliceCount : int) =
    inherit ImageSubresourceRange(image, aspect, level, 1, baseSlice, sliceCount)
    member x.Level = level
    member x.Size = x.MaxSize
    member x.Item with get (slice : int) = x.[0, slice]
    member x.GetSlice (minSlice : Option<int>, maxSlice : Option<int>) = x.GetSlice(0, minSlice, maxSlice)
    member x.VkImageSubresourceLayers = VkImageSubresourceLayers(x.VkImageAspectFlags, uint32 level, uint32 baseSlice, uint32 sliceCount)

and ImageSubresourceLevels(image : Image, aspect : TextureAspect, baseLevel : int, levelCount : int, slice : int) =
    inherit ImageSubresourceRange(image, aspect, baseLevel, levelCount, slice, 1)
    member x.Slice = slice
    member x.Item with get (i : int) = x.[i, 0]
    member x.GetSlice (minLevel : Option<int>, maxLevel : Option<int>) = x.GetSlice(minLevel, maxLevel, 0)

and ImageSubresource(image : Image, aspect : TextureAspect, level : int, slice : int) =
    inherit ImageSubresourceLayers(image, aspect, level, slice, 1)
    member x.Slice = slice
    member x.VkImageSubresource = VkImageSubresource(x.VkImageAspectFlags, uint32 level, uint32 slice)

type ImageProperties =
    { Dimension      : TextureDimension
      Format         : TextureFormat
      IsMultisampled : bool }

[<AutoOpen>]
module internal ImagePropertiesExtensions =

    type FShade.GLSL.GLSLSamplerType with
        member x.Properties =
            let format =
                if x.isShadow then TextureFormat.DepthComponent32f
                elif x.IsInteger then TextureFormat.Rgba8i
                else TextureFormat.Rgba8

            { Dimension      = x.dimension.TextureDimension
              Format         = format
              IsMultisampled = x.isMS }

    type FShade.GLSL.GLSLImageType with
        member x.Properties =
            let format =
                match x.format with
                | Some fmt -> fmt.TextureFormat
                | _ -> if x.IsInteger then TextureFormat.Rgba8i else TextureFormat.Rgba8

            { Dimension      = x.dimension.TextureDimension
              Format         = format
              IsMultisampled = x.isMS }

[<AutoOpen>]
module DeviceTensorCommandExtensions =

    type CopyCommand with


        static member Copy(src : ImageSubresourceLayers, srcOffset : V3i, dst : ImageSubresourceLayers, dstOffset : V3i, size : V3i) =
            CopyCommand.ImageToImageCmd(
                src.Image.Handle,
                VkImageLayout.TransferSrcOptimal,
                dst.Image.Handle,
                VkImageLayout.TransferDstOptimal,
                VkImageCopy(
                    src.VkImageSubresourceLayers,
                    VkOffset3D(srcOffset.X, srcOffset.Y, srcOffset.Z),
                    dst.VkImageSubresourceLayers,
                    VkOffset3D(dstOffset.X, dstOffset.Y, dstOffset.Z),
                    VkExtent3D(size.X, size.Y, size.Z)
                ),
                0UL
            )

        static member Copy(src : ImageSubresourceLayers, dst : ImageSubresourceLayers) =
            CopyCommand.Copy(src, V3i.Zero, dst, V3i.Zero, src.Size)

        static member TransformLayout(img : ImageSubresourceRange, srcLayout : VkImageLayout, dstLayout : VkImageLayout) =
            CopyCommand.TransformLayout(img.Image.Handle, img.VkImageSubresourceRange, srcLayout, dstLayout)

        static member Release(img : ImageSubresourceRange, srcLayout : VkImageLayout, dstLayout : VkImageLayout, dstQueueFamily : DeviceQueueFamily) =
            CopyCommand.Release(img.Image.Handle, img.VkImageSubresourceRange, srcLayout, dstLayout, dstQueueFamily.Index)

        static member Release(img : ImageSubresourceRange, layout : VkImageLayout, dstQueueFamily : DeviceQueueFamily) =
            CopyCommand.Release(img.Image.Handle, img.VkImageSubresourceRange, layout, layout, dstQueueFamily.Index)

        static member SyncImage(img : ImageSubresourceRange, layout : VkImageLayout) =
            CopyCommand.SyncImage(img.Image.Handle, img.VkImageSubresourceRange, layout)


// ===========================================================================================
// Image Command Extensions
// ===========================================================================================
[<AutoOpen>]
module ``Image Command Extensions`` =

    open KHRSwapchain
    open Vulkan11

    type CommandBuffer with

        member internal cmd.ImageBarrier(img : ImageSubresourceRange,
                                         srcLayout : VkImageLayout, dstLayout : VkImageLayout,
                                         srcStage : VkPipelineStageFlags, srcAccess : VkAccessFlags,
                                         dstStage : VkPipelineStageFlags, dstAccess : VkAccessFlags,
                                         srcQueue : uint32, dstQueue : uint32)  =

            let srcStage, srcAccess = (srcStage, srcAccess) ||> filterSrcStageAndAccess cmd.QueueFamily.Stages
            let dstStage, dstAccess = (dstStage, dstAccess) ||> filterDstStageAndAccess cmd.QueueFamily.Stages

            let imageMemoryBarrier =
                VkImageMemoryBarrier(
                    srcAccess, dstAccess,
                    srcLayout, dstLayout,
                    srcQueue, dstQueue,
                    img.Image.Handle,
                    img.VkImageSubresourceRange
                )

            imageMemoryBarrier |> NativePtr.pin (fun pBarrier ->
                VkRaw.vkCmdPipelineBarrier(
                    cmd.Handle,
                    srcStage, dstStage,
                    VkDependencyFlags.None,
                    0u, NativePtr.zero,
                    0u, NativePtr.zero,
                    1u, pBarrier
                )
            )

    type Command with

        static member ImageBarrier(img : ImageSubresourceRange,
                                   srcLayout : VkImageLayout, dstLayout : VkImageLayout,
                                   srcStage : VkPipelineStageFlags, srcAccess : VkAccessFlags,
                                   dstStage : VkPipelineStageFlags, dstAccess : VkAccessFlags) =

            if img.Image.IsNull || dstLayout = VkImageLayout.Undefined || dstLayout = VkImageLayout.Preinitialized then
                Command.Nop
            else
                { new Command() with
                    member x.Compatible = QueueFlags.All
                    member x.Enqueue (cmd : CommandBuffer) =
                        cmd.AppendCommand()

                        cmd.ImageBarrier(
                            img, srcLayout, dstLayout,
                            srcStage, srcAccess, dstStage, dstAccess,
                            VkQueueFamilyIgnored, VkQueueFamilyIgnored
                        )

                        img.Image.Layout <- dstLayout
                        cmd.AddResource img.Image
                }

        static member Acquire(src : ImageSubresourceRange, srcLayout : VkImageLayout, dstLayout : VkImageLayout, srcQueue : DeviceQueueFamily) =
            { new Command() with
                member x.Compatible = QueueFlags.All
                member x.Enqueue(cmd) =
                    cmd.AppendCommand()

                    cmd.ImageBarrier(
                        src, srcLayout, dstLayout,
                        VkPipelineStageFlags.TopOfPipeBit, VkAccessFlags.None,
                        VkImageLayout.toDstStageFlags dstLayout,
                        VkImageLayout.toDstAccessFlags dstLayout,
                        uint32 srcQueue.Index,
                        uint32 cmd.QueueFamily.Index
                    )

                    cmd.AddResource src.Image
            }

        static member Acquire(src : ImageSubresourceRange, layout : VkImageLayout, srcQueue : DeviceQueueFamily) =
            Command.Acquire(src, layout, layout, srcQueue)

        static member Copy(src : ImageSubresourceLayers, srcOffset : V3i, dst : ImageSubresourceLayers, dstOffset : V3i, size : V3i) =
            if src.SliceCount <> dst.SliceCount then
                failf "cannot copy image: { srcSlices = %A, dstSlices = %A }" src.SliceCount dst.SliceCount

            { new Command() with
                member x.Compatible = QueueFlags.All
                member x.Enqueue cmd =
                    let copy =
                        VkImageCopy(
                            src.VkImageSubresourceLayers,
                            VkOffset3D(srcOffset.X, srcOffset.Y, srcOffset.Z),
                            dst.VkImageSubresourceLayers,
                            VkOffset3D(dstOffset.X, dstOffset.Y, dstOffset.Z),
                            VkExtent3D(size.X, size.Y, size.Z)
                        )

                    cmd.AppendCommand()
                    copy |> NativePtr.pin (fun pCopy ->
                        VkRaw.vkCmdCopyImage(cmd.Handle, src.Image.Handle, src.Image.Layout, dst.Image.Handle, dst.Image.Layout, 1u, pCopy)
                    )

                    cmd.AddResource src.Image
                    cmd.AddResource dst.Image
            }

        static member Copy(src : ImageSubresourceLayers, dst : ImageSubresourceLayers) =
            let srcSize = src.Size
            let dstSize = dst.Size

            if srcSize <> dstSize then
                failf "cannot copy image: { srcSize = %A; dstSize = %A }" srcSize dstSize

            Command.Copy(src, V3i.Zero, dst, V3i.Zero, srcSize)

        static member Copy(src : ImageSubresourceRange, dst : ImageSubresourceRange) =
            if src.LevelCount <> dst.LevelCount then
                failf "cannot copy image: { srcLevels = %A; dstLevels = %A }" src.LevelCount dst.LevelCount

            if src.SliceCount <> dst.SliceCount then
                failf "cannot copy image: { srcSlices = %A; dstSlices = %A }" src.SliceCount dst.SliceCount

            if src.MaxSize <> dst.MaxSize then
                failf "cannot copy image: { srcSize = %A; dstSize = %A }" src.LevelCount dst.LevelCount

            command {
                for i in 0 .. src.LevelCount-1 do
                    do! Command.Copy(src.[i, *], dst.[i, *])
            }


        static member Copy(src : Buffer, srcOffset : int64, srcStride : V2i, dst : ImageSubresourceLayers, dstOffset : V3i, size : V3i) =
            { new Command() with
                member x.Compatible = QueueFlags.All
                member x.Enqueue cmd =
                    let copy =
                        VkBufferImageCopy(
                            uint64 srcOffset,
                            uint32 srcStride.X,
                            uint32 srcStride.Y,
                            dst.VkImageSubresourceLayers,
                            VkOffset3D(dstOffset.X, dstOffset.Y, dstOffset.Z),
                            VkExtent3D(size.X, size.Y, size.Z)
                        )

                    cmd.AppendCommand()
                    copy |> NativePtr.pin (fun pCopy ->
                        VkRaw.vkCmdCopyBufferToImage(cmd.Handle, src.Handle, dst.Image.Handle, dst.Image.Layout, 1u, pCopy)
                    )

                    cmd.AddResource src
                    cmd.AddResource dst.Image
            }

        static member Copy(src : ImageSubresourceLayers, srcOffset : V3i, dst : Buffer, dstOffset : int64, dstStride : V2i, size : V3i) =
            { new Command() with
                member x.Compatible = QueueFlags.All
                member x.Enqueue cmd =
                    let copy =
                        VkBufferImageCopy(
                            uint64 dstOffset,
                            uint32 dstStride.X,
                            uint32 dstStride.Y,
                            src.VkImageSubresourceLayers,
                            VkOffset3D(srcOffset.X, srcOffset.Y, srcOffset.Z),
                            VkExtent3D(size.X, size.Y, size.Z)
                        )

                    cmd.AppendCommand()
                    copy |> NativePtr.pin (fun pCopy ->
                        VkRaw.vkCmdCopyImageToBuffer(cmd.Handle, src.Image.Handle, src.Image.Layout, dst.Handle, 1u, pCopy)
                    )

                    cmd.AddResource src.Image
                    cmd.AddResource dst
            }

        static member ResolveMultisamples(src : ImageSubresourceLayers, srcLayout : VkImageLayout, srcOffset : V3i,
                                          dst : ImageSubresourceLayers, dstLayout : VkImageLayout, dstOffset : V3i,
                                          size : V3i) =

            if src.SliceCount <> dst.SliceCount then
                failf "cannot resolve image: { srcSlices = %A; dstSlices = %A }" src.SliceCount dst.SliceCount

            if dst.Aspect <> TextureAspect.Color then
                failf "cannot automatically resolve non-color textures"

            if src.Image.Format <> dst.Image.Format then
                failf "cannot resolve image with format %A to image with format %A (formats must match)" src.Image.Format dst.Image.Format

            if not <| VkFormat.supportsFeature dst.Image.Device VkFormatFeatureFlags.ColorAttachmentBit dst.Image.Format then
                failf "cannot resolve to image with format %A (format does not support color attachments)" dst.Image.Format

            { new Command() with
                member x.Compatible = QueueFlags.Graphics
                member x.Enqueue (cmd : CommandBuffer) =
                    let resolve =
                        VkImageResolve(
                            src.VkImageSubresourceLayers,
                            VkOffset3D(srcOffset.X, srcOffset.Y, srcOffset.Z),
                            dst.VkImageSubresourceLayers,
                            VkOffset3D(dstOffset.X, dstOffset.Y, dstOffset.Z),
                            VkExtent3D(size.X, size.Y, size.Z)
                        )

                    cmd.AppendCommand()
                    resolve |> NativePtr.pin (fun pResolve ->
                        VkRaw.vkCmdResolveImage(cmd.Handle, src.Image.Handle, srcLayout, dst.Image.Handle, dstLayout, 1u, pResolve)
                    )

                    cmd.AddResource src.Image
                    cmd.AddResource dst.Image
            }

        static member ResolveMultisamples(src : ImageSubresourceLayers, srcOffset : V3i, dst : ImageSubresourceLayers, dstOffset : V3i, size : V3i) =
            { new Command() with
                member x.Compatible = QueueFlags.Graphics
                member x.Enqueue (cmd : CommandBuffer) =
                    Command.ResolveMultisamples(src, src.Image.Layout, srcOffset, dst, dst.Image.Layout, dstOffset, size).Enqueue(cmd)
            }

        static member ResolveMultisamples(src : ImageSubresourceLayers, srcLayout : VkImageLayout,
                                          dst : ImageSubresourceLayers, dstLayout : VkImageLayout) =
            if src.Size <> dst.Size then
                failf "cannot copy image: { srcSize = %A; dstSize = %A }" src.LevelCount dst.LevelCount

            Command.ResolveMultisamples(src, srcLayout, V3i.Zero, dst, dstLayout, V3i.Zero, src.Size)

        static member ResolveMultisamples(src : ImageSubresourceLayers, dst : ImageSubresourceLayers) =
            { new Command() with
                member x.Compatible = QueueFlags.Graphics
                member x.Enqueue (cmd : CommandBuffer) =
                    Command.ResolveMultisamples(src, src.Image.Layout, dst, dst.Image.Layout).Enqueue(cmd)
            }

        static member Blit(src : ImageSubresourceLayers, srcLayout : VkImageLayout, srcRange : Box3i,
                           dst : ImageSubresourceLayers, dstLayout : VkImageLayout, dstRange : Box3i, filter : VkFilter,
                           [<Optional; DefaultParameterValue(true)>] inclusiveRanges : bool) =
            if src.Image.Samples > 1 || dst.Image.Samples > 1 then
                failf "cannot blit from or to multisampled images"

            // Blitting depth-stencil formats in particular is optional, e.g. RADV cannot blit into
            // D32_SFLOAT_S8_UINT.
            if not <| VkFormat.supportsFeature src.Image.Device VkFormatFeatureFlags.BlitSrcBit src.Image.Format then
                failf "cannot blit from image with format %A (format does not support blit sources)" src.Image.Format

            if not <| VkFormat.supportsFeature dst.Image.Device VkFormatFeatureFlags.BlitDstBit dst.Image.Format then
                failf "cannot blit to image with format %A (format does not support blit destinations)" dst.Image.Format

            { new Command() with
                member x.Compatible = QueueFlags.Graphics
                member x.Enqueue cmd =

                    let mutable srcOffsets = VkOffset3D_2()

                    let inline extend (b : Box3i) =
                        let mutable min = b.Min
                        let mutable max = b.Max

                        if max.X >= min.X then max.X <- 1 + max.X
                        else min.X <- min.X + 1

                        if max.Y >= min.Y then max.Y <- 1 + max.Y
                        else min.Y <- min.Y + 1

                        if max.Z >= min.Z then max.Z <- 1 + max.Z
                        else min.Z <- min.Z + 1

                        Box3i(min, max)

                    let srcRange = if inclusiveRanges then extend srcRange else srcRange
                    let dstRange = if inclusiveRanges then extend dstRange else dstRange

                    srcOffsets.[0] <- VkOffset3D(srcRange.Min.X, srcRange.Min.Y, srcRange.Min.Z)
                    srcOffsets.[1] <- VkOffset3D(srcRange.Max.X, srcRange.Max.Y, srcRange.Max.Z)

                    let mutable dstOffsets = VkOffset3D_2()
                    dstOffsets.[0] <- VkOffset3D(dstRange.Min.X, dstRange.Min.Y, dstRange.Min.Z)
                    dstOffsets.[1] <- VkOffset3D(dstRange.Max.X, dstRange.Max.Y, dstRange.Max.Z)

                    let filter =
                        match filter with
                        | VkFilter.Linear when VkFormat.supportsLinearBlit src.Image.Device src.Image.Format ->
                            VkFilter.Linear
                        | _ ->
                            VkFilter.Nearest

                    let blit =
                        VkImageBlit(
                            src.VkImageSubresourceLayers,
                            srcOffsets,
                            dst.VkImageSubresourceLayers,
                            dstOffsets
                        )

                    cmd.AppendCommand()
                    blit |> NativePtr.pin (fun pBlit ->
                        VkRaw.vkCmdBlitImage(cmd.Handle, src.Image.Handle, srcLayout, dst.Image.Handle, dstLayout, 1u, pBlit, filter)
                    )

                    cmd.AddResource src.Image
                    cmd.AddResource dst.Image
            }

        static member Blit(src : ImageSubresourceLayers, srcLayout : VkImageLayout,
                           dst : ImageSubresourceLayers, dstLayout : VkImageLayout,
                           dstRange : Box3i, filter : VkFilter,
                           [<Optional; DefaultParameterValue(true)>] inclusiveRange : bool) =
            Command.Blit(
                src, srcLayout, Box3i(V3i.Zero, src.Size - (if inclusiveRange then V3i.III else V3i.Zero)),
                dst, dstLayout, dstRange, filter, inclusiveRange
            )

        static member Blit(src : ImageSubresourceLayers, srcLayout : VkImageLayout, srcRange : Box3i,
                           dst : ImageSubresourceLayers, dstLayout : VkImageLayout, filter : VkFilter,
                           [<Optional; DefaultParameterValue(true)>] inclusiveRange : bool) =
            Command.Blit(
                src, srcLayout, srcRange,
                dst, dstLayout, Box3i(V3i.Zero, dst.Size - (if inclusiveRange then V3i.III else V3i.Zero)), filter
            )

        static member Blit(src : ImageSubresourceLayers, srcLayout : VkImageLayout, dst : ImageSubresourceLayers, dstLayout : VkImageLayout, filter : VkFilter) =
            Command.Blit(src, srcLayout, Box3i(V3i.Zero, src.Size - V3i.III), dst, dstLayout, Box3i(V3i.Zero, dst.Size - V3i.III), filter)

        static member Sync(img : ImageSubresourceRange, layout : VkImageLayout, srcAccess : VkAccessFlags, dstAccess : VkAccessFlags) =
            Command.ImageBarrier(
                img, layout, layout,
                VkImageLayout.toSrcStageFlags layout, srcAccess,
                VkImageLayout.toDstStageFlags layout, dstAccess
            )

        static member Sync(img : ImageSubresourceRange, layout : VkImageLayout, srcStage : VkPipelineStageFlags, srcAccess : VkAccessFlags) =
            Command.ImageBarrier(
                img, layout, layout,
                srcStage, srcAccess,
                VkImageLayout.toDstStageFlags layout,
                VkImageLayout.toDstAccessFlags layout
            )

        static member GenerateMipMaps (img : ImageSubresourceRange, [<Optional; DefaultParameterValue(0)>] baseLevel : int) =
            if img.Image.IsNull || baseLevel + 1 >= img.LevelCount then
                Command.Nop
            else
                if not <| VkFormat.supportsMipmapGeneration img.Image.Device img.Image.Format then
                    raise <| NotSupportedException($"[Vk] Format {img.Image.Format} does not support mipmap generation.")

                let filter =
                    if VkFormat.supportsLinearBlit img.Image.Device img.Image.Format then
                        VkFilter.Linear
                    else
                        Log.warn "[Vk] Format %A does not support linear filtering, using nearest filtering for mipmap generation" img.Image.Format
                        VkFilter.Nearest

                { new Command() with
                    member x.Compatible = QueueFlags.Graphics
                    member x.Enqueue cmd =
                        let oldLayout = img.Image.Layout
                        cmd.Enqueue <| Command.TransformLayout(img.[baseLevel,*], oldLayout, VkImageLayout.TransferSrcOptimal)

                        for l = baseLevel + 1 to img.LevelCount - 1 do
                            cmd.Enqueue <| Command.TransformLayout(img.[l,*], oldLayout, VkImageLayout.TransferDstOptimal)
                            cmd.Enqueue <| Command.Blit(img.[l - 1, *], VkImageLayout.TransferSrcOptimal, img.[l, *], VkImageLayout.TransferDstOptimal, filter)
                            cmd.Enqueue <| Command.TransformLayout(img.[l,*], VkImageLayout.TransferDstOptimal, VkImageLayout.TransferSrcOptimal)

                        cmd.Enqueue <| Command.TransformLayout(img.[baseLevel .. img.LevelCount - 1,*], VkImageLayout.TransferSrcOptimal, oldLayout)
                        cmd.AddResource img.Image
                }

        static member TransformLayout(img : ImageSubresourceRange, source : VkImageLayout, target : VkImageLayout) =
            Command.ImageBarrier(
                img, source, target,
                VkImageLayout.toSrcStageFlags source,
                VkImageLayout.toSrcAccessFlags source,
                VkImageLayout.toDstStageFlags target,
                VkImageLayout.toDstAccessFlags target
            )

        static member TransformLayout(img : Image, levels : Range1i, slices : Range1i, target : VkImageLayout) =
            if img.IsNull || target = VkImageLayout.Undefined || target = VkImageLayout.Preinitialized then
                Command.Nop
            else
                { new Command() with
                    member x.Compatible = QueueFlags.All
                    member x.Enqueue (cmd : CommandBuffer) =
                        if img.Layout <> target then
                            let source = img.Layout
                            let aspect = VkFormat.toAspect img.Format
                            Command.TransformLayout(img.[unbox (int aspect), levels.Min .. levels.Max, slices.Min .. slices.Max], source, target).Enqueue(cmd)
                }

        static member TransformLayout(img : Image, level : int, slice : int, target : VkImageLayout) =
            Command.TransformLayout(img, Range1i(level), Range1i(slice), target)

        static member TransformLayout(img : Image, target : VkImageLayout) =
            Command.TransformLayout(img, Range1i(0, img.MipMapLevels - 1), Range1i(0, img.Layers - 1), target)

        static member SyncPeers (img : ImageSubresourceLayers, ranges : array<Range1i * Box3i>) =
            { new Command() with
                member x.Compatible = QueueFlags.All
                member x.Enqueue(cmd) =

                    let mutable totalSize = 0L

                    if img.Image.PeerHandles.Length > 0 then
                        cmd.AppendCommand()

                        let baseImage = img.Image
                        let deviceIndices = baseImage.Device.PhysicalDeviceGroup.AllIndicesArr


                        for di in deviceIndices do
                            VkRaw.vkCmdSetDeviceMask(cmd.Handle, 1u <<< int di)

                            let srcSlices, srcRange = ranges.[int di]

                            for ci in 0 .. baseImage.PeerHandles.Length - 1 do
                                let srcSub = img.[srcSlices.Min .. srcSlices.Max].VkImageSubresourceLayers
                                let copy =
                                    VkImageCopy(
                                        srcSub,
                                        VkOffset3D(srcRange.Min.X, srcRange.Min.Y, srcRange.Min.Z),
                                        srcSub,
                                        VkOffset3D(srcRange.Min.X, srcRange.Min.Y, srcRange.Min.Z),
                                        VkExtent3D(1+srcRange.SizeX, 1+srcRange.SizeY, 1+srcRange.SizeZ)
                                    )

                                if di = 0u then
                                    let imgSize = int64 copy.extent.width * int64 copy.extent.height * int64 copy.extent.depth * 4L
                                    totalSize <- totalSize + imgSize * int64 copy.srcSubresource.layerCount

                                copy |> NativePtr.pin (fun pCopy ->
                                    VkRaw.vkCmdCopyImage(
                                        cmd.Handle,
                                        baseImage.Handle, VkImageLayout.TransferSrcOptimal,
                                        baseImage.PeerHandles.[ci], VkImageLayout.TransferDstOptimal,
                                        1u, pCopy
                                    )
                                )

                        VkRaw.vkCmdSetDeviceMask(cmd.Handle, baseImage.Device.PhysicalDevice.DeviceMask)

                        let mem =
                            VkMemoryBarrier(
                                VkAccessFlags.TransferWriteBit,
                                VkAccessFlags.TransferReadBit ||| VkAccessFlags.TransferWriteBit
                            )
                        mem |> NativePtr.pin (fun pMem ->
                            VkRaw.vkCmdPipelineBarrier(
                                cmd.Handle,
                                VkPipelineStageFlags.TransferBit,
                                VkPipelineStageFlags.TransferBit,
                                VkDependencyFlags.DeviceGroupBit,
                                1u, pMem,
                                0u, NativePtr.zero,
                                0u, NativePtr.zero
                            )
                        )

                    cmd.AddResource img.Image
            }

        static member SyncPeersDefault(img : Image, dstLayout : VkImageLayout) =
            if img.PeerHandles.Length > 0 then
                let device = img.Device
                let arrayRange = Range1i(0, img.Layers - 1)
                let ranges =
                    let range =
                        {
                            frMin = V2i.Zero;
                            frMax = img.Size.XY - V2i.II
                            frLayers = arrayRange
                        }
                    range.Split(int device.PhysicalDevices.Length)

                command {
                    do! Command.TransformLayout(img, VkImageLayout.TransferSrcOptimal)

                    let aspect = (img :> IBackendTexture).Format.Aspect

                    let subResource = img.[aspect, 0]
                    let ranges =
                        ranges |> Array.map (fun { frMin = min; frMax = max; frLayers = layers} ->
                            layers, Box3i(V3i(min,0), V3i(max, 0))
                        )

                    do! Command.SyncPeers(subResource, ranges)
                    do! Command.TransformLayout(img, dstLayout)
                }
            else
                Command.Nop

    // We hide these methods since they use ClearColor, which has
    // implicit conversion operators for better C# interop. They would take precedence over the SRTP variants defined below, resulting in warnings.
    // We also cannot move the implementation to the SRTP variants directly, since they make use of private functions.
    module ``Internal Clear Commands`` =

        type Command with

            static member ClearColorImpl(img : ImageSubresourceRange, color : ClearColor) =
                if img.Image.IsNull then
                    Command.Nop
                else
                    if img.Aspect <> TextureAspect.Color then
                        failf "cannot clear image with aspect %A using color" img.Aspect

                    { new Command() with
                        member x.Compatible = QueueFlags.Graphics ||| QueueFlags.Compute
                        member x.Enqueue cmd =
                            let originalLayout = img.Image.Layout

                            cmd.Enqueue (Command.TransformLayout(img.Image, VkImageLayout.TransferDstOptimal))

                            let clearValue =
                                if VkFormat.isIntegerFormat img.Image.Format then
                                    VkClearColorValue(int32 = color.Integer)
                                else
                                    VkClearColorValue(float32 = color.Float)

                            let range = img.VkImageSubresourceRange
                            clearValue |> NativePtr.pin (fun pClear ->
                                range |> NativePtr.pin (fun pRange ->
                                    cmd.AppendCommand()
                                    VkRaw.vkCmdClearColorImage(cmd.Handle, img.Image.Handle, VkImageLayout.TransferDstOptimal, pClear, 1u, pRange)
                                )
                            )
                            cmd.Enqueue (Command.TransformLayout(img.Image, originalLayout))
                            cmd.AddResource img.Image
                    }

            static member ClearDepthStencilImpl(img : ImageSubresourceRange, depth : float32, stencil : uint32) =
                if img.Image.IsNull then
                    Command.Nop
                else
                    if not (img.Aspect.HasFlag(TextureAspect.Depth) || img.Aspect.HasFlag(TextureAspect.Stencil)) then
                        failf "cannot clear image with aspect %A using depth/stencil" img.Aspect

                    { new Command() with
                        member x.Compatible = QueueFlags.Graphics
                        member x.Enqueue cmd =
                            let originalLayout = img.Image.Layout
                            cmd.Enqueue (Command.TransformLayout(img.Image, VkImageLayout.TransferDstOptimal))

                            let mutable clearValue = VkClearDepthStencilValue(depth, stencil)
                            let mutable range = img.VkImageSubresourceRange
                            clearValue |> NativePtr.pin (fun pClear ->
                                range |> NativePtr.pin (fun pRange ->
                                    cmd.AppendCommand()
                                    VkRaw.vkCmdClearDepthStencilImage(cmd.Handle, img.Image.Handle, VkImageLayout.TransferDstOptimal, pClear, 1u, pRange)
                                )
                            )
                            cmd.Enqueue (Command.TransformLayout(img.Image, originalLayout))
                            cmd.AddResource img.Image
                    }

    open ``Internal Clear Commands``

    type Command with

        static member inline ClearColor(img : ImageSubresourceRange, color : ^Color) =
            Command.ClearColorImpl(img, ClearValues.Conversion.toColor color)

        static member inline ClearDepthStencil(img : ImageSubresourceRange, depth : ^Depth, stencil : ^Stencil) =
            Command.ClearDepthStencilImpl(img, ClearValues.Conversion.toDepth depth, ClearValues.Conversion.toStencil stencil)


[<AutoOpen>]
module private ImageExtensions =

    type Image with
        member x.IsCubeOr2D =
            match x.Dimension with
            | TextureDimension.Texture2D | TextureDimension.TextureCube -> true
            | _ -> false

// ===========================================================================================
// Image functions
// ===========================================================================================
[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Image =
    open System.Collections.Concurrent
    open Vulkan11

    [<Literal>]
    let internal defaultUsage =
        VkImageUsageFlags.TransferSrcBit |||
        VkImageUsageFlags.TransferDstBit |||
        VkImageUsageFlags.SampledBit |||
        VkImageUsageFlags.StorageBit

    let rec create' (concurrent : bool) (export : ImageExport)
                    (dimension : TextureDimension) (usage : VkImageUsageFlags) (format : VkFormat)
                    (mipMapLevels : int) (count : int) (samples : int) (size : V3i) (device : Device) : Image =

        let features = device.PhysicalDevice.GetImageFormatFeatures(format)

        let usage =
            // Metal does not support multisampled storage images
            if samples > 1 && not device.EnabledFeatures.Shaders.StorageImageMultisample then
                usage &&& ~~~VkImageUsageFlags.StorageBit
            else
                usage

        if features = VkFormatFeatureFlags.None then
            match VkFormat.tryGetNextBetter format with
            | Some format -> create' concurrent export dimension usage format mipMapLevels count samples size device
            | None -> failf "bad image format %A" format
        else
            let mayHavePeers =
                device.IsDeviceGroup &&
                (
                    (usage &&& VkImageUsageFlags.ColorAttachmentBit <> VkImageUsageFlags.None) ||
                    (usage &&& VkImageUsageFlags.DepthStencilAttachmentBit <> VkImageUsageFlags.None) ||
                    (usage &&& VkImageUsageFlags.StorageBit <> VkImageUsageFlags.None)
                )

            let flags =
                if dimension = TextureDimension.TextureCube then VkImageCreateFlags.CubeCompatibleBit
                else VkImageCreateFlags.None

            let flags =
                if mayHavePeers then VkImageCreateFlags.AliasBit ||| flags
                else flags

            let layers =
                match dimension with
                | TextureDimension.TextureCube -> 6 * (count |> max 1)
                | _ -> count |> max 1

            let size =
                match dimension with
                | TextureDimension.Texture1D -> V3i(size.X, 1, 1)
                | TextureDimension.Texture2D -> V3i(size.X, size.Y, 1)
                | TextureDimension.TextureCube -> V3i(size.X, size.X, 1)
                | _ -> size

            let typ =
                VkImageType.ofTextureDimension dimension

            let usage =
                usage |> VkImageUsageFlags.filterSupported features

            let properties, externalMemoryProperties =
                let external =
                    if export.IsEnabled then
                        if not <| device.IsExtensionEnabled Extensions.ExternalMemory then
                            failf $"Cannot export image memory because {Extensions.ExternalMemory} is not supported"

                        VkExternalMemoryHandleTypeFlags.OpaqueBit
                    else
                        VkExternalMemoryHandleTypeFlags.None

                device.PhysicalDevice.GetImageProperties(format, typ, VkImageTiling.Optimal, usage, flags, external)

            if export.IsEnabled && not externalMemoryProperties.IsExportable then
                failf $"Cannot export {format} image with usage {usage}"

            let maxExtent = V3l.OfExtent properties.maxExtent

            if Vec.anyGreater (V3l size) maxExtent then
                failf "cannot create %A image with size %A (maximum is %A)" format size maxExtent

            if uint32 layers > properties.maxArrayLayers then
                failf "cannot create %A image with %d layers (maximum is %d)" format layers properties.maxArrayLayers

            if uint32 mipMapLevels > properties.maxMipLevels then
                failf "cannot create %A image with %d mip-map levels (maximum is %d)" format mipMapLevels properties.maxMipLevels

            let samples =
                let counts = VkSampleCountFlags.toSet properties.sampleCounts
                if counts.Contains samples then samples
                else
                    let max = Set.maxElement counts
                    Log.warn "[Vulkan] cannot create %A image with %d samples (using %d instead)" format samples max
                    max

            let mutable externalMemoryInfo = VkExternalMemoryImageCreateInfo VkExternalMemoryHandleTypeFlags.OpaqueBit
            // externalMemoryInfo's address is embedded in info.pNext and read by every
            // vkCreateImage / CreateImage below, so its pin must stay alive across them all.
            use pExternalMemoryInfo = fixed &externalMemoryInfo

            let pNext =
                if export.IsEnabled then NativePtr.toNativeInt pExternalMemoryInfo
                else 0n

            let mutable info =
                VkImageCreateInfo(
                    pNext,
                    flags,
                    typ,
                    format,
                    VkExtent3D(uint32 size.X, uint32 size.Y, uint32 size.Z),
                    uint32 mipMapLevels,
                    uint32 layers,
                    enum<VkSampleCountFlags> samples,
                    VkImageTiling.Optimal,
                    usage,
                    (if concurrent then device.SharingMode else VkSharingMode.Exclusive),
                    (if concurrent then device.QueueFamilyCount else 0u),
                    (if concurrent then device.QueueFamilyIndices else NativePtr.zero),
                    VkImageLayout.Undefined
                )

            if mayHavePeers then
                let struct (handle, memory) = device.DeviceMemory.CreateImage(&info, export = export.IsEnabled, bind = false, mayAlias = true)

                let indices = device.PhysicalDeviceGroup.AllIndicesArr
                let handles = Array.zeroCreate indices.Length
                handles.[0] <- handle
                use pHandles = fixed handles

                for i in 1 .. indices.Length - 1 do
                    let pHandle = pHandles |> NativePtr.step i
                    use pInfo = fixed &info
                    VkRaw.vkCreateImage(device.Handle, pInfo, NativePtr.zero, pHandle)
                        |> check "could not create image"

                for off in 0 .. indices.Length - 1 do
                    use pDeviceIndices =
                        fixed Array.init indices.Length (fun i ->
                            indices.[(i+off) % indices.Length] |> uint32
                        )

                    let mutable groupInfo =
                        VkBindImageMemoryDeviceGroupInfo(
                            uint32 indices.Length, pDeviceIndices,
                            0u, NativePtr.zero
                        )

                    use pGroupInfo = fixed &groupInfo
                    memory.BindImage(handles.[off], 0UL, pGroupInfo)

                let result =
                    new Image(
                        device, handles.[0], size, mipMapLevels, layers, samples, dimension, format, usage, memory,
                        VkImageLayout.Undefined,
                        peerHandles = Array.skip 1 handles
                    )

                device.perform {
                    for i in 1 .. handles.Length - 1 do
                        let img = new Image(device, handles.[i], size, mipMapLevels, layers, samples, dimension, format, usage, memory, VkImageLayout.Undefined)
                        do! Command.TransformLayout(img, VkImageLayout.TransferDstOptimal)
                }

                result

            else
                let struct (handle, memory) = device.DeviceMemory.CreateImage(&info, export = export.IsEnabled)

                match export with
                | ImageExport.Enable preferArray ->
                    new ExportedImage(
                        device, handle, size, mipMapLevels, layers, samples, dimension, format, usage, preferArray, memory, VkImageLayout.Undefined
                    )

                | _ ->
                    new Image(device, handle, size, mipMapLevels, layers, samples, dimension, format, usage, memory, VkImageLayout.Undefined)

    let create (dimension : TextureDimension) (usage : VkImageUsageFlags) (format : VkFormat)
               (mipMapLevels : int) (count : int) (samples : int) (size : V3i) (device : Device) : Image =
        create' false ImageExport.Disable dimension usage format mipMapLevels count samples size device

    /// Returns an uninitialized image with size 8 in each dimension, used as NullTexture counter-part
    let internal getNull =
        let store = ConcurrentDictionary<Device * ImageProperties, Lazy<Image>>()

        fun (properties : ImageProperties) (device : Device) ->
            let image =
                store.GetOrAdd((device, properties), fun (device, properties as key) ->
                    lazy (
                        let size = V3i 8
                        let format = VkFormat.ofTextureFormat properties.Format
                        let samples = if properties.IsMultisampled then 2 else 1
                        let image =
                            let img = device |> create properties.Dimension defaultUsage format 1 1 samples size
                            img.Name <- "Null"

                            { new Image(img) with
                                override x.Name
                                    with get() = base.Name
                                    and set name = ()
                            }

                        device.perform {
                            do! Command.TransformLayout(image, VkImageLayout.ShaderReadOnlyOptimal)
                        }

                        device.OnDispose.Add(fun _ ->
                            store.TryRemove key |> ignore
                            image.Dispose()
                        )

                        image
                    )
                ).Value

            image.AddReference()
            image

    let copy (src : Image) (srcBaseSlice : int) (srcBaseLevel : int)
             (dst : Image) (dstBaseSlice : int) (dstBaseLevel : int)
             (slices : int) (levels : int) =
        let srcLayout = src.Layout
        let dstLayout = dst.Layout

        let aspect =
            let src = src.TextureFormat.Aspect
            let dst = dst.TextureFormat.Aspect
            src &&& dst

        src.Device.perform {
            if srcLayout <> VkImageLayout.TransferSrcOptimal then do! Command.TransformLayout(src, VkImageLayout.TransferSrcOptimal)
            if dstLayout <> VkImageLayout.TransferDstOptimal then do! Command.TransformLayout(dst, VkImageLayout.TransferDstOptimal)
            if src.Samples = dst.Samples then
                do! Command.Copy(
                    src.[aspect, srcBaseLevel .. srcBaseLevel + levels - 1, srcBaseSlice .. srcBaseSlice + slices - 1],
                    dst.[aspect, dstBaseLevel .. dstBaseLevel + levels - 1, dstBaseSlice .. dstBaseSlice + slices - 1]
                )
            else
                for l in 0 .. levels - 1 do
                    let srcLevel = srcBaseLevel + l
                    let dstLevel = dstBaseLevel + l
                    do! Command.ResolveMultisamples(
                        src.[aspect, srcLevel, srcBaseSlice .. srcBaseSlice + slices - 1],
                        dst.[aspect, dstLevel, dstBaseSlice .. dstBaseSlice + slices - 1]
                    )

            if srcLayout <> VkImageLayout.TransferSrcOptimal then do! Command.TransformLayout(src, srcLayout)
            if dstLayout <> VkImageLayout.TransferDstOptimal then do! Command.TransformLayout(dst, dstLayout)
        }

    let blit (src : ImageSubresourceLayers) (srcRegion : Box3i)
             (dst : ImageSubresourceLayers) (dstRegion : Box3i) =
        let srcLayout = src.Image.Layout
        let dstLayout = dst.Image.Layout

        let srcSize = srcRegion.Size
        let srcOffset =
            if src.Image.IsCubeOr2D then
                V3i(srcRegion.Min.X, src.Size.Y - (srcRegion.Min.Y + srcSize.Y), srcRegion.Min.Z)
            else
                srcRegion.Min

        let dstSize = dstRegion.Size
        let dstOffset =
            if dst.Image.IsCubeOr2D then
                V3i(dstRegion.Min.X, dst.Size.Y - (dstRegion.Min.Y + dstSize.Y), dstRegion.Min.Z)
            else
                dstRegion.Min

        src.Image.Device.perform {
            if srcLayout <> VkImageLayout.TransferSrcOptimal then do! Command.TransformLayout(src, srcLayout, VkImageLayout.TransferSrcOptimal)
            if dstLayout <> VkImageLayout.TransferDstOptimal then do! Command.TransformLayout(dst, dstLayout, VkImageLayout.TransferDstOptimal)

            if srcRegion.IsValid && srcSize = dstSize then
                if src.Image.Samples = dst.Image.Samples then
                    do! Command.Copy(src, srcOffset, dst, dstOffset, srcSize)
                else
                    do! Command.ResolveMultisamples(src, srcOffset, dst, dstOffset, srcSize)
            else
                do! Command.Blit(
                    src, VkImageLayout.TransferSrcOptimal, Box3i.FromMinAndSize(srcOffset, srcSize),
                    dst, VkImageLayout.TransferDstOptimal, Box3i.FromMinAndSize(dstOffset, dstSize),
                    VkFilter.Linear, inclusiveRanges = false
                )

            if srcLayout <> VkImageLayout.TransferSrcOptimal then do! Command.TransformLayout(src, VkImageLayout.TransferSrcOptimal, srcLayout)
            if dstLayout <> VkImageLayout.TransferDstOptimal then do! Command.TransformLayout(dst, VkImageLayout.TransferDstOptimal, dstLayout)
        }


[<AbstractClass; Sealed; Extension>]
type ContextImageExtensions private() =

    [<Extension>]
    static member inline CreateImage(this : Device,
                                     size : V3i, mipMapLevels : int, count : int, samples : int, dim : TextureDimension, fmt : VkFormat, usage : VkImageUsageFlags,
                                     export : ImageExport) =
        this |> Image.create' false export dim usage fmt mipMapLevels count samples size

    [<Extension>]
    static member inline CreateImage(this : Device,
                                     size : V3i, mipMapLevels : int, count : int, samples : int, dim : TextureDimension, fmt : VkFormat, usage : VkImageUsageFlags,
                                     [<Optional; DefaultParameterValue(false)>] export : bool) =
        let export = if export then ImageExport.Enable false else ImageExport.Disable
        this.CreateImage(size, mipMapLevels, count, samples, dim, fmt, usage, export)

    [<Extension>]
    static member inline CreateImage(this : Device,
                                     size : V3i, mipMapLevels : int, count : int, samples : int, dim : TextureDimension, fmt : TextureFormat, usage : VkImageUsageFlags,
                                     export : ImageExport) =
        let fmt = VkFormat.ofTextureFormat fmt
        this.CreateImage(size, mipMapLevels, count, samples, dim, fmt, usage, export)

    [<Extension>]
    static member inline CreateImage(this : Device,
                                     size : V3i, mipMapLevels : int, count : int, samples : int, dim : TextureDimension, fmt : TextureFormat, usage : VkImageUsageFlags,
                                     [<Optional; DefaultParameterValue(false)>] export : bool) =
        let fmt = VkFormat.ofTextureFormat fmt
        this.CreateImage(size, mipMapLevels, count, samples, dim, fmt, usage, export)


[<AutoOpen>]
module internal ImageRanges =

    module ImageSubresource =
        let ofTextureSubResource (src : ITextureSubResource) =
            let srcImage = src.Texture |> unbox<Image>
            srcImage.[src.Aspect, src.Level, src.Slice]

    module ImageSubresourceRange =
        let ofTextureRange (src : ITextureRange) =
            let srcImage = src.Texture |> unbox<Image>
            srcImage.[src.Aspect, src.Levels.Min .. src.Levels.Max, src.Slices.Min .. src.Slices.Max]

    module ImageSubresourceLayers =
        let ofFramebufferOutput (src : IFramebufferOutput) =
            match src with
            | :? Image as img ->
                img.[img.TextureFormat.Aspect, 0, *]

            | :? ITextureLevel as src ->
                let srcImage = src.Texture |> unbox<Image>
                srcImage.[src.Aspect, src.Level, src.Slices.Min .. src.Slices.Max]

            | _ ->
                failf "unexpected IFramebufferOutput: %A" src