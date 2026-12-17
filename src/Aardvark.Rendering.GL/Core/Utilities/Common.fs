namespace Aardvark.Rendering.GL

open System
open System.Runtime.InteropServices
open OpenTK.Graphics.OpenGL4
open System.Text.RegularExpressions
open Aardvark.Base
open Aardvark.Rendering

[<AutoOpen>]
module private ErrorUtilities =

    let inline failf' (exn : string -> #exn) fmt =
        Printf.kprintf (fun str ->
            let str =
                if String.IsNullOrEmpty str then "An error occurred"
                else string (Char.ToUpper str.[0]) + str.Substring(1)

            let msg = $"[GL] {str}"
            Report.Error msg
            raise <| exn msg
        ) fmt

    let inline failf fmt =
        failf' Exception fmt

// profileMask:
// GL_CONTEXT_CORE_PROFILE_BIT          1
// GL_CONTEXT_COMPATIBILITY_PROFILE_BIT 2
// contextFlags:
// GL_CONTEXT_FLAG_FORWARD_COMPATIBLE_BIT 1
// GL_CONTEXT_FLAG_DEBUG_BIT              2
// GL_CONTEXT_FLAG_ROBUST_ACCESS_BIT      4
// GL_CONTEXT_FLAG_NO_ERROR_BIT           8
type Driver =
    { device        : GPUVendor
      vendor        : string
      renderer      : string
      glsl          : Version
      glslString    : string
      version       : Version
      versionString : string
      profileMask   : int
      contextFlags  : int
      extensions    : Set<string> }

[<CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Driver =

    /// Loads the NVIDIA driver library on Windows, so that systems with NVIDIA Optimus use the dedicated GPU.
    /// Has to be called before the first context is created. Does nothing if EnvVar.AARDVARK_GL_NO_FORCE_NVIDIA is enabled.
    let tryForceNvidia() =
        if RuntimeInformation.IsOSPlatform OSPlatform.Windows && not <| EnvVar.IsEnabled EnvVar.AARDVARK_GL_NO_FORCE_NVIDIA then
            DynamicLinker.tryLoadLibrary "nvapi64.dll" |> ignore

    let private versionRx = Regex @"^[ \t\r\n]*((?:[0-9]+\.)*[0-9]+)"

    let parseGLVersion (str : string) =
        let m = versionRx.Match str
        if m.Success then
            let str = m.Groups.[1].Value

            let v =
                str.Split('.')
                |> Array.map Int32.Parse
                |> Array.toList
                //|> List.collect clean

            match v with
            | [] -> failwithf "could not read version from: %A" str
            | [a] -> Version(a, 0, 0)
            | [a;b] -> Version(a, b, 0)
            | a::b::c::_ -> Version(a, b, c)
        else
            failwithf "could not read version from: %A" str

    let tryParseGLVersion (str : string) =
        try Some (parseGLVersion str) with _ -> None

    let parseGLSLVersion (str : string) =
        let m = versionRx.Match str
        if m.Success then
            let str = m.Groups.[1].Value

            let v =
                str.Split('.')
                |> Array.map Int32.Parse
                |> Array.toList

            match v with
            | [] -> failwithf "could not read version from: %A" str
            | [a] -> Version(a, 0, 0)
            | a::b::_ ->
                if b > 9 then
                    Version(a, b/10, b%10)
                else
                    Version(a, b, 0)
        else
            failwithf "could not read version from: %A" str

    let tryParseGLSLVersion (str : string) =
        try Some (parseGLSLVersion str) with _ -> None

    let readInfo() =
        let vendor = GL.GetString(StringName.Vendor)
        let renderer = GL.GetString(StringName.Renderer)

        let versionStr = GL.GetString(StringName.Version)
        let version =
            match tryParseGLVersion versionStr with
            | Some v -> v
            | _ ->
                Log.warn "[GL] Failed to parse OpenGL version string: %s" versionStr
                Version()

        let glslStr = GL.GetString(StringName.ShadingLanguageVersion)
        let glslVersion =
            match tryParseGLSLVersion glslStr with
            | Some v -> v
            | _ ->
                Log.warn "[GL] Failed to parse GLSL version string: %s" glslStr
                Version()

        let profileMask =  GL.GetInteger(unbox<_> OpenTK.Graphics.OpenGL4.All.ContextProfileMask)
        let contextFlags = GL.GetInteger(GetPName.ContextFlags)

        let pat = (vendor + "_" + renderer).ToLower()
        let gpu =
            if pat.Contains "nvidia" then GPUVendor.nVidia
            elif pat.Contains "ati" || pat.Contains "amd" then GPUVendor.AMD
            elif pat.Contains "intel" then GPUVendor.Intel
            else GPUVendor.Unknown

        let mutable extensions = Set.empty
        let extensionCount = GL.GetInteger(GetPName.NumExtensions)
        for i in 0..extensionCount-1 do
            let name = GL.GetString(StringNameIndexed.Extensions, i)
            extensions <- Set.add name extensions

        {
            device        = gpu
            vendor        = vendor
            renderer      = renderer
            glsl          = glslVersion
            glslString    = glslStr
            version       = version
            versionString = versionStr
            profileMask   = profileMask
            contextFlags  = contextFlags
            extensions    = extensions
        }

    let print (verbosity: int) (driver: Driver) =
        Report.Line(verbosity, "[GL] vendor: {0}", driver.vendor)
        Report.Line(verbosity, "[GL] renderer: {0}",  driver.renderer)
        Report.Line(verbosity, "[GL] version: {0}", driver.versionString)
        Report.Line(verbosity, "[GL] profileMask: {0}", driver.profileMask)
        Report.Line(verbosity, "[GL] contextFlags: {0}", driver.contextFlags)

        Report.Begin(verbosity, "[GL] extensions")
        for e in driver.extensions do
            Report.Line(verbosity, e)
        Report.End(verbosity) |> ignore

[<AutoOpen>]
module GLExtensions =

    type GL with
        static member UnbindAllBuffers() =
            GL.BindBuffer(OpenTK.Graphics.OpenGL4.BufferTarget.ArrayBuffer, 0)
            GL.BindBuffer(OpenTK.Graphics.OpenGL4.BufferTarget.ElementArrayBuffer, 0)
            GL.BindBuffer(OpenTK.Graphics.OpenGL4.BufferTarget.CopyReadBuffer, 0)
            GL.BindBuffer(OpenTK.Graphics.OpenGL4.BufferTarget.CopyWriteBuffer, 0)
            GL.BindBuffer(OpenTK.Graphics.OpenGL4.BufferTarget.DrawIndirectBuffer, 0)
            for i in 0 .. 7 do
                GL.BindBufferBase(OpenTK.Graphics.OpenGL4.BufferRangeTarget.UniformBuffer, i, 0)

module internal DrawBuffers =

    let ofSignature (signature : IFramebufferSignature) =
        Array.init signature.ColorAttachmentSlots (fun i ->
            if signature.ColorAttachments.ContainsKey i then
                DrawBuffersEnum.ColorAttachment0 + unbox i
            else
                DrawBuffersEnum.None
        )