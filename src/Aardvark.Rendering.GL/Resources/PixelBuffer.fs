namespace Aardvark.Rendering.GL

open Aardvark.Base
open Aardvark.Rendering
open OpenTK.Graphics.OpenGL4
open Microsoft.FSharp.NativeInterop
open System.Runtime.InteropServices
open Aardvark.Rendering.GL

#nowarn "9"

[<RequireQualifiedAccess>]
type internal PixelBuffer =
    | Host   of nativeptr<byte>
    | Native of BufferTarget

    member x.Pixels =
        match x with
        | Host ptr -> NativePtr.toNativeInt ptr
        | Native _ -> 0n

module internal PixelBuffer =

    let private enabledByDefault =
        not <| RuntimeInformation.IsOSPlatform OSPlatform.OSX

    /// Returns whether transfers with the given target use a pixel buffer object, see EnvVar.AARDVARK_GL_PIXEL_BUFFERS.
    let private isEnabled (target : BufferTarget) =
        match EnvVar.AARDVARK_GL_PIXEL_BUFFERS with
        | value when EnvVar.IsSet value ->
            match value.Trim().ToLowerInvariant() with
            | "on" | "1" | "true" | "yes" -> true
            | "off" | "0" | "false" | "no" -> false
            | "pack" -> target = BufferTarget.PixelPackBuffer
            | "unpack" -> target = BufferTarget.PixelUnpackBuffer
            | _ -> enabledByDefault
        | _ ->
            enabledByDefault

    let private usingNative (target : BufferTarget) (flags : BufferStorageFlags) (sizeInBytes : nativeint) (f : PixelBuffer -> 'T) =
        let pbo = GL.GenBuffer()
        GL.BindBuffer(target, pbo)
        GL.Check "could not bind PBO"

        GL.Dispatch.BufferStorage(target, sizeInBytes, 0n, flags)
        GL.Check "could not initialize PBO"

        try
            f (PixelBuffer.Native target)
        finally
            GL.BindBuffer(target, 0)
            GL.Check "could not unbind PBO"

            GL.DeleteBuffer(pbo)
            GL.Check "could not delete PBO"

    let private usingHost (sizeInBytes : nativeint) (f : PixelBuffer -> 'T) =
        let ptr = NativePtr.alloc<byte> (int sizeInBytes)

        try
            f (PixelBuffer.Host ptr)
        finally
            NativePtr.free ptr

    let using (target : BufferTarget) (flags : BufferStorageFlags) (sizeInBytes : nativeint) (f : PixelBuffer -> 'T) =
        if isEnabled target then usingNative target flags sizeInBytes f
        else usingHost sizeInBytes f

    let pack (sizeInBytes : nativeint) (f : PixelBuffer -> 'T) =
        using BufferTarget.PixelPackBuffer (BufferStorageFlags.MapReadBit ||| BufferStorageFlags.ClientStorageBit) sizeInBytes f

    let unpack (sizeInBytes : nativeint) (f : PixelBuffer -> 'T) =
        using BufferTarget.PixelUnpackBuffer (BufferStorageFlags.MapWriteBit ||| BufferStorageFlags.ClientStorageBit) sizeInBytes f

    let mapped (access : BufferAccess) (f : nativeint -> 'T) = function
        | PixelBuffer.Native target ->
            let dst = GL.MapBuffer(target, access)
            GL.Check "could not map PBO"

            try
                f dst
            finally
                let worked = GL.UnmapBuffer(target)
                if not worked then Log.warn "[GL] could not unmap buffer"
                GL.Check "could not unmap PBO"

        | PixelBuffer.Host ptr ->
            ptr |> NativePtr.toNativeInt |> f