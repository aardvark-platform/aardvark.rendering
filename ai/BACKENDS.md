# OpenGL and Vulkan Backends

Reference for backend-specific implementations, context management, and runtime selection.

---

## 1. Backend Architecture

Both OpenGL (GL) and Vulkan backends implement `IRuntime` with different strategies:

| Aspect | OpenGL | Vulkan |
|--------|--------|--------|
| **State Model** | Stateful (glState tracks current bindings) | Stateless (commands recorded to buffer) |
| **Context** | `Context` with a pool of `ContextHandle`s (one current per thread) | `Device` wrapping `VkDevice` (thread-safe) |
| **Concurrency** | Multi-context per GPU, reader-writer locks | Single device, lock-free command buffer pools |
| **Pipeline Caching** | Per-(signature, effect, topology) | Per-(signature, effect, topology) + VkPipeline caching |
| **Shader Format** | GLSL (runtime compilation via FShade) | SPIR-V (runtime compilation via FShade) |
| **Memory Model** | OpenGL memory implicit, manual management | VMA (Vulkan Memory Allocator) |
| **Resource Sharing** | Shared across contexts in pool | Shared via device handles |
| **Debug Support** | GL debug output callbacks | VkDebugUtilsMessenger |

**Common Interface:** Both implement `IRuntime`, which inherits `IFramebufferRuntime` (and through it `ITextureRuntime` and `IBufferRuntime`), `IComputeRuntime`, `IQueryRuntime`, `IRaytracingRuntime` and `ILodRuntime`.

---

## 2. OpenGL Backend

### Context Creation and Initialization

```fsharp
open Aardvark.Rendering
open Aardvark.Rendering.GL

// Step 1: Create an OS-specific context (GLFW, WPF, WinForms)
let ctx = new Context(...)

// Step 2: Create runtime with optional debug level
let runtime = new Runtime(DebugLevel.Normal)

// Step 3: Initialize runtime (binds context, loads GL extensions)
runtime.Initialize(ctx)

// Now runtime is ready for resource creation
let buffer = runtime.CreateBuffer(1024UL, BufferUsage.All, BufferStorage.Device)
```

**DebugLevel enum:**
- `None`: No debugging, max performance
- `Minimal`: Errors/warnings logged, no exceptions
- `Normal`: Detailed info, exceptions on GPU errors
- `Full`: Complete debug info, KHR_debug callbacks enabled, 20-30% perf hit

### GL.Runtime Class Structure

**Key members** (`src/Aardvark.Rendering.GL/Runtime/Runtime.fs`):
- `Context : Context` - the context object; its `ResourceContexts` are the pooled handles for resource creation and `Context.MemoryUsage` tracks allocations
- `ContextLock : IDisposable` - makes a context current on the calling thread
- `Initialize(context)` - binds the context after construction
- `DebugConfig`, `ShaderCachePath` - debug settings and the on-disk shader cache location
- the `IRuntime` capability members (`SupportsShaderFloat64`, `MaxStorageBufferBytes`, ...)

### Resource Management (Multi-Context)

GL uses **context pooling** for resource creation without blocking render thread:

```fsharp
// Main render thread
use _ = runtime.ContextLock
task.Run(token, renderToken, output)

// Resource creation (background thread)
// Automatically uses context from pool
let tex = runtime.CreateTexture(...)
let buf = runtime.CreateBuffer(...)
```

**Multi-context rules:**
- Resources created in any context are shared, because every context is created with the first one as its parent (`RuntimeConfig.RobustContextSharing` serializes creation when drivers misbehave)
- VAOs are **NOT** shared; each context builds its own
- Textures, buffers, samplers, programs **ARE** shared
- GL state (`glBindBuffer`, `glBindTexture`, etc.) is per-context

### Shader Compilation Pipeline

```fsharp
// FShade effect (F# DSL)
let myEffect = effect {
    vertex fun v -> { v with pos = uniform.ProjectionMatrix * v.pos }
    fragment fun _ -> C4f.White
}

// Compile for specific framebuffer and topology
let surface = runtime.PrepareEffect(fboSig, myEffect, IndexedGeometryMode.TriangleList)
// ↓ Internally:
// 1. Translate F# quotations to GLSL
// 2. Compile GLSL via GL shader compiler
// 3. Link into program
// 4. Cache by (signature, effect, topology)
```

### Storage Images

Storage images declared by graphics shaders are bound read-write when the pipeline state is applied (`pImageBindings` in `src/Aardvark.Rendering.GL/Management/PreparedRenderObject.fs`), and a memory barrier covering shader image access, texture fetches and texture updates is issued after an object that uses them, so `imageStore` writes are visible to later fetches and downloads.

### Buffer Ranges

GL binds buffers whole: an `IBufferRange` that does not cover its entire buffer is rejected for storage, vertex and index buffers (`checkRange` in `src/Aardvark.Rendering.GL/Management/ResourceManager.fs`) instead of silently binding the parent from offset zero. Vulkan binds sub-ranges at their offset.

### Pixel Buffers

Texture uploads and downloads go through pixel buffer objects, except on macOS. The environment variable `AARDVARK_GL_PIXEL_BUFFERS` overrides this to work around driver bugs: `on`, `pack` (downloads only), `unpack` (uploads only) or `off`; other values keep the default. Known Mesa bug ([#17310](https://gitlab.freedesktop.org/mesa/mesa/-/work_items/17310)): partial downloads of 3D textures to a pixel buffer ignore the z-offset and return the first slices; use `unpack` there.

### GLVM Integration

GLVM is a **native C++ instruction-based command buffer** that optimizes GL state changes:

```fsharp
// P/Invoke wrapper (Aardvark.Rendering.GL.Core.GLVM)
[<DllImport("glvm")>]
extern void vmInit()  // MUST call after GL context is current

// GLVM reduces redundant state changes
// Example: drawing 1000 objects with same shader
// Without GLVM: 1000 × glUseProgram calls
// With GLVM: 1 × glUseProgram + 1000 draw calls (state cached)
```

**GLVM caveats:**
- Must be initialized AFTER GL context creation (function pointers loaded)
- VAOs created by GLVM are context-specific; switching contexts invalidates cache
- Redundancy checks may skip necessary calls if external code modifies GL state

### Debug Configuration

```fsharp
let runtime = new Runtime(DebugLevel.Full)
// Enables:
// - GL_KHR_debug callbacks for errors/warnings
// - Slower validation in buffer/texture operations
// - Named resources for debug tools (RenderDoc, etc.)
```

Access debug output:

```fsharp
// Via callback in Core/DebugOutput.fs
// Errors logged to console/log file
// Use RenderDoc or APITrace to capture GL calls
```

---

## 3. Vulkan Backend

### Device Creation and Initialization

```fsharp
open Aardvark.Rendering.Vulkan

// The usual way: the headless application creates instance, device and runtime
let app = new HeadlessVulkanApplication(DebugLevel.Normal)
let runtime = app.Runtime

// By hand:
// Step 1: Create the instance; the debug config (validation layers, messenger) lives here
let instance = new Instance(DebugLevel.Normal, layers, extensions)
let physicalDevice = instance.Devices |> DeviceChooserAuto(preferDedicated = true).Run

// Step 2: Create the device (extensions and features); it owns the VMA allocator and the pipeline cache
let device = physicalDevice.CreateDevice(deviceExtensions, selectFeatures)

// Step 3: Create the runtime (resource manager and debug output; the config comes from the device)
let runtime = new Runtime(device)
```

### Device Selection

`DeviceChooser.Run` (`src/Aardvark.Rendering.Vulkan/Core/Platform/DeviceChooser.fs`) first honours the environment variable `AARDVARK_VULKAN_DEVICE`: `integrated`, `discrete` (or `dedicated`), or a case-insensitive part of a device name. A match is used and not written to the device cache; a value that matches no device logs a warning listing the available devices and falls back to the regular choice. A chooser can opt out with `AllowEnvironmentOverride`. Without the variable a single device is used directly; with several, the cached choice from the config directory is used unless the chooser ignores the cache (`DeviceChooserAuto` does, and ranks dedicated and conformant devices first).

### Vulkan.Runtime Class Structure

**Key members** (`src/Aardvark.Rendering.Vulkan/Runtime/Runtime.fs`):
- `Device : Device` - the device wrapper (`PhysicalDevice`, `GraphicsFamily`, memory allocator, pipeline cache, `GetMemoryStatistics`)
- `ResourceManager` - caches of prepared resources, descriptor sets and pipelines
- `ContextLock` - the device token
- `DebugConfig`, `ShaderCachePath`, `DeviceCount`
- the `IRuntime` capability members (`SupportsShaderFloat64`, `SupportsUnboundedSamplerArrays`, ...)

### Vulkan Command Encoding

Vulkan records commands into `VkCommandBuffer` via native VKVM library:

```fsharp
// Render task internally records:
// vkCmdBindPipeline
// vkCmdBindDescriptorSets
// vkCmdBindVertexBuffers / vkCmdBindIndexBuffer
// vkCmdDrawIndexed (or vkCmdDraw)
// vkCmdPipelineBarrier (implicit resource barriers)
```

**Advantages over GL:**
- Commands recorded once, replayed many times (frame N and N+1 can reuse same buffer)
- Multi-threading: record commands on multiple threads in parallel
- Explicit synchronization: no implicit state tracking

A prepared command reports whether its stream changed when it is compiled or updated, and the command task re-records its command buffer only when a command reported a change or the output or the resources changed. A content-only change that marks the tree keeps the recorded buffer (`PrintRenderTaskRecompile` logs the cause of each re-recording).

Compute dispatches of the command API (`RuntimeCommand.Dispatch`) cannot run inside a render pass. Each is recorded into a separate compute stream that the task replays before the pass begins, re-recorded every frame with the current descriptor set and group count, with a barrier for transfer and compute writes before the dispatch and one from compute writes to vertex reads after it.

### VKVM Integration

VKVM is a **Vulkan helper library** (P/Invoke via `Aardvark.Rendering.Vulkan.Wrapper`):

```fsharp
// Low-level resource binding
VKVM.vmBindDescriptorSets(...)
VKVM.vmBindIndexBuffer(...)
VKVM.vmBindVertexBuffers(...)
VKVM.vmDraw(...)  // unified interface for direct/indirect, indexed/non-indexed

// VMA (Vulkan Memory Allocator) is a separate binding: Vma.* in Aardvark.Rendering.Vulkan.Wrapper/VMA.fs
```

**Key struct: DrawCall (union)**

```fsharp
[<StructLayout(LayoutKind.Explicit)>]
type DrawCall =
    struct
        [<FieldOffset(0)>] val mutable IsIndirect : uint8
        [<FieldOffset(1)>] val mutable IsIndexed  : uint8
        // Direct mode: array of DrawCallInfo
        [<FieldOffset(8)>] val mutable DrawCalls  : nativeptr<DrawCallInfo>
        // Indirect mode: buffer + offset
        [<FieldOffset(8)>] val mutable DrawCallBuffer : DrawCallBuffer
    end
```

### Shader Compilation to SPIR-V

```fsharp
let myEffect = effect {
    vertex fun v -> { v with pos = uniform.ProjectionMatrix * v.pos }
    fragment fun _ -> C4f.White
}

let surface = runtime.PrepareEffect(fboSig, myEffect, mode)
// ↓ Internally:
// 1. Translate F# quotations to GLSL
// 2. Compile GLSL → SPIR-V via glslang
// 3. Reflect SPIR-V for descriptor sets
// 4. Create VkShaderModule
// 5. Cache pipeline state
```

### Sample Shading

A fragment shader that reads `gl_SampleID` or `gl_SamplePosition` is marked as needing sample shading (`ShaderProgram.SampleShading`). Multisampled pipelines built from such a program set `sampleShadingEnable` with `minSampleShading = 1.0`, so the shader runs once per sample; Vulkan has no equivalent of the GL rule that `gl_SampleID` forces per-sample shading. `gl_SampleMaskIn` alone does not trigger it: it is available at pixel rate too and then yields the primitive's whole coverage mask. Source: `src/Aardvark.Rendering.Vulkan/Resources/Shaders/ShaderProgram.fs`, `Resources/Pipeline/PipelineStates.fs`.

### Time Queries

`CreateTimeQuery` returns a query that does nothing and reports zero, and logs a warning, when the graphics queue family has no valid timestamp bits; writing timestamps on such a family would be invalid usage (`src/Aardvark.Rendering.Vulkan/Resources/Query/TimeQuery.fs`).

### Memory Statistics

`Device.GetMemoryStatistics()` returns one `MemoryHeapStatistics` per memory heap: flags, capacity, the number of blocks and live allocations with their sizes, and the usage and budget the allocator reports (a cheap budget query; usage and budget are accurate when `VK_EXT_memory_budget` is enabled). `Device.PrintMemoryUsage` prints the same figures. Tests use it to check that a frame allocated nothing new.

### Driver Workarounds

NVIDIA drivers read a 32-byte value such as `dmat4` from a storage buffer 16 bytes early when the buffer's base address is 16-byte but not 32-byte aligned, although that placement is valid. Buffers with storage usage therefore get a 32-byte minimum memory alignment on NVIDIA (`minStorageBufferAlignment` in `src/Aardvark.Rendering.Vulkan/Resources/Buffers/Buffer.fs`); other vendors keep the driver-reported alignment. Reproduction: https://github.com/hyazinthh/repro-nvidia-dmat4.

### Pipeline Caching

Vulkan caches `VkPipeline` objects (expensive to create):

In memory, `ResourceManager.pipelineCache` shares a `VkPipeline` between all draws with the same program, render pass, vertex input, input assembly, rasterizer, color blend, depth/stencil and multisample state (plus the specialization, see below). On disk, the device's `VkPipelineCache` (`src/Aardvark.Rendering.Vulkan/Core/Device/PipelineCache.fs`) is loaded when the device is created and written when it is disposed, to `CachingProperties.CacheDirectory/Pipelines/{entryAssembly}_{deviceId}.pipeline_cache`; a file whose vendor, device, driver version or cache UUID differ is discarded.

**Specialization constants** (`uniform?SpecializationConstant?Name`, see SG-PATTERNS.md) are part of the pipeline identity. A specialized pipeline is compiled on a background thread (`BackgroundSpecialization` in `src/Aardvark.Rendering.Vulkan/Management/ResourceManager.fs`); meanwhile the render object uses the unspecialized pipeline of the same state, which runs the shader with the constants' defaults. The compile works on a private snapshot of the create-infos, is tagged with the input versions, and its result is adopted only while those versions are still current; a failed compile keeps the fallback until an input changes.

### Debug Configuration

```fsharp
let app = new HeadlessVulkanApplication(DebugLevel.Full)   // the config goes to the Instance
// Enables:
// - VK_LAYER_KHRONOS_validation layer with the ValidationLayerConfig features
// - VkDebugUtilsMessenger callbacks
// - GPU-assisted validation when ShaderBasedValidation = GpuAssisted (ValidationLayerConfig.Full)
// - Warnings on incorrect usage
```

---

## 4. Choosing a Backend

**For most new projects, either backend works.** Both implement `IRuntime` and are interchangeable. When no specific constraints apply, Vulkan is slightly preferred.

### Decision Factors

| Constraint | Backend | Reason |
|------------|---------|--------|
| Raytracing (RTX) | Vulkan | GL lacks raytracing API |
| Legacy/older hardware | GL | Better driver compatibility |
| macOS + geometry shaders | GL | MoltenVK lacks geometry shader support |
| macOS + compute shaders | Vulkan | GL on macOS lacks compute |
| Multi-threaded rendering | Vulkan | GL context is thread-bound |
| Debugging | GL | Better error messages |

### macOS Feature Trade-off

| Feature | GL | Vulkan (MoltenVK) |
|---------|:--:|:-----------------:|
| Geometry Shaders | ✓ | ✗ |
| Compute Shaders | ✗ | ✓ |

### MoltenVK Workarounds

On portability-subset devices (MoltenVK) the Vulkan backend behaves differently in three places, all no-ops on conformant drivers:

- Command streams are replayed inline into the primary command buffer every frame instead of being recorded into a secondary command buffer, because `vkCmdExecuteCommands` crashes in MoltenVK (`src/Aardvark.Rendering.Vulkan/Runtime/CommandTask.fs`, `ComputeTask.fs`, `RaytracingTask.fs`). The environment variable `AARDVARK_VULKAN_INLINE_COMMANDS=1` forces the inline replay on any device for testing.
- spirv-opt is skipped even when `OptimizeShaders` is set: it strips unreferenced buffer declarations and the holes break MoltenVK's argument-buffer layout (`Resources/Shaders/ShaderModule.fs`).
- With vsync the swapchain prefers FIFO over Mailbox presentation; Mailbox renders uncapped and can saturate the GPU into a hang on MoltenVK (`Swapchain/SwapchainDescription.fs`).

The environment variable `AARDVARK_VULKAN_LIBRARY` names the Vulkan library to load (a library name or an absolute path) and wins over `VulkanLoader.LibraryNames` and `PreferMoltenVK`. It is the only way to select a specific loader on macOS, where `DYLD_*` variables are stripped by SIP. It is read once, when the library is first loaded (`src/Aardvark.Rendering.Vulkan.Wrapper/Loader.fs`).

### Feature Comparison

| Feature | GL | Vulkan |
|---------|----|----|
| Raytracing | ✗ | ✓ (VK_KHR_ray_tracing_pipeline, VK_KHR_acceleration_structure) |
| Sparse Textures | ✗ | ✗ (`CreateSparseTexture` is not implemented on either backend) |
| Conservative Rasterization | ✓ (NV ext) | ✓ |
| Multi-queue | ✗ | ✓ |
| Async Compute | ✗ | ✓ |
| Unbounded sampler and storage-buffer arrays | ✗ | ✓ (descriptor indexing; not on MoltenVK) |
| Indirect Rendering | ✓ | ✓ |
| Fragment Shader Interlock | ✓ (GL_ARB_fragment_shader_interlock) | ✓ (VK_EXT_fragment_shader_interlock, `DeviceFeatures.Shaders.FragmentShader*Interlock`) |

---

## 5. Context and Device Management

### Thread Safety

**OpenGL:**
```fsharp
// GL is stateful and thread-bound
use _ = runtime.ContextLock  // Acquires context on current thread
let data = runtime.Download(buffer, offset, dst, size)
// Without lock: may crash or corrupt state
```

**Vulkan:**
```fsharp
// VkDevice is thread-safe; no lock needed for resource creation
let buffer = runtime.CreateBuffer(...)
let texture = runtime.CreateTexture(...)
// Safe from multiple threads
// Command recording may need per-thread pools
```

### Resource Sharing Between Contexts

**GL (multi-context):**
```fsharp
let ctx1 = new Context(...)
let ctx2 = new Context(..., shareContext = Some ctx1)

let runtime1 = new Runtime(DebugLevel.Normal)
runtime1.Initialize(ctx1)

let runtime2 = new Runtime(DebugLevel.Normal)
runtime2.Initialize(ctx2)

// ctx1 and ctx2 share buffers, textures, programs
// NOT VAOs (must rebuild per-context)
let buf = runtime1.CreateBuffer(...)
use _ = runtime2.ContextLock
runtime2.Upload(buf, data, 0UL, size)  // Same buffer, different context
```

**Vulkan (single device):**
```fsharp
let device = Device.Create(...)
let runtime = new Runtime(device)

// All resources exist in single device; no sharing concept
let buf1 = runtime.CreateBuffer(...)
let buf2 = runtime.CreateBuffer(...)
// buf1 and buf2 coexist in device memory
```

---

## 6. Resource Caching

### Shader/Pipeline Caching (Both Backends)

Compiled shaders and pipelines cached by key:

```fsharp
type CacheKey = {
    FramebufferSignature : IFramebufferSignature
    Effect : Effect
    Topology : IndexedGeometryMode
}

// First call: compiles shader, caches
let surface1 = runtime.PrepareEffect(sig, effect, mode)

// Second call: reuses cached shader
let surface2 = runtime.PrepareEffect(sig, effect, mode)

// Different topology: new compilation
let surface3 = runtime.PrepareEffect(sig, effect, mode2)
```

**GL caching location:** `src/Aardvark.Rendering.GL/Resources/Shaders/Program.fs` (programs); `Management/ResourceCache.fs` is the generic resource cache

**Vulkan caching location:** `src/Aardvark.Rendering.Vulkan/Management/ResourceManager.fs`

### VAO Caching (GL Only)

GLVM caches Vertex Array Objects per-context:

```fsharp
// First render: creates VAO via hglBindVertexAttributes
task.Run(token, renderToken, output)

// Second frame (same context): reuses VAO
task.Run(token, renderToken, output)

// Context switched: VAO invalidated, regenerates
```

### Descriptor Sets and Pools (Vulkan Only)

A descriptor set resource is cached per layout and binding list (`ResourceManager.CreateDescriptorSet`), so only objects whose adaptive descriptor bindings are identical share a `VkDescriptorSet`. Each resource keeps a version per element and rewrites only the descriptors whose version changed. Sets are allocated from a device-wide pool bag (`DescriptorPoolBag` in `src/Aardvark.Rendering.Vulkan/Resources/Descriptors/DescriptorSet.fs`): a pool holds up to 1024 sets and is sized from the layouts it serves, allocation falls back to a new pool on fragmentation or out-of-pool-memory errors, and a pool whose sets have all been freed is reset and kept for reuse while the bag holds at most 8 pools. A layout whose last binding is an unbounded array uses a variable descriptor count: the set is allocated at the number of elements actually used and reallocated when that number grows. Pipeline layout creation checks each stage's descriptor totals across all sets against the device's per-stage limits and fails with the cause, since several unbounded arrays reserve their full capacity each.

---

## 7. Debug Configuration

### DebugLevel (Both Backends)

```fsharp
type DebugLevel =
    | None       // No checks, max perf
    | Minimal    // Errors logged
    | Normal     // Info + exceptions on GPU errors
    | Full       // Complete debugging, callbacks enabled
```

**GL specific:**
```fsharp
let runtime = new Runtime(DebugLevel.Full)
// Enables GL_KHR_debug callbacks
// Named objects for RenderDoc
// Validation of buffer ranges, texture sizes, etc.
```

**Vulkan specific:**
```fsharp
let app = new HeadlessVulkanApplication(DebugLevel.Full)
// Enables VK_LAYER_KHRONOS_validation
// VkDebugUtilsMessenger callbacks
// GPU-assisted validation (ValidationLayerConfig.Full sets ShaderBasedValidation = GpuAssisted)
```

### RenderDoc Integration

Both backends output debug names:

```fsharp
buffer.Name <- "VertexBuffer_Mesh_A"
texture.Name <- "Diffuse_Texture_1024x1024"

// In RenderDoc: F12 to capture frame
// Inspect resources by name
```

---

## 8. Usage Patterns

### Pattern 1: Creating a GL Renderer

```fsharp
open Aardvark.Rendering.GL
open Aardvark.Application

// Create windowed application (handles context creation)
let app = OpenGlApplication()

// Runtime auto-initialized by application
let runtime = app.Runtime

// Create resources
let fboSig = runtime.CreateFramebufferSignature(
    [DefaultSemantic.Colors, TextureFormat.Rgba8],
    TextureFormat.Depth24Stencil8,
    1
)

let effect = effect {
    vertex fun v ->
        { v with pos = uniform.ModelViewProj * v.pos }
    fragment fun v ->
        v.color
}

let ro = RenderObject()
ro.Surface <- Surface.Effect effect
ro.VertexAttributes <- AttributeProvider.ofMap <| Map.ofList [
    DefaultSemantic.Positions, positionBuffer
]
ro.Uniforms <- UniformProvider.ofMap <| Map.ofList [
    Symbol.Create "ModelViewProj", AVal.constant m44f
]

let task = runtime.CompileRender(fboSig, cset [ro])
task.Update(AdaptiveToken.Top, RenderToken.Empty)
task.Run(AdaptiveToken.Top, RenderToken.Empty, OutputDescription.ofFramebuffer fbo)
```

### Pattern 2: Creating a Vulkan Renderer

```fsharp
open Aardvark.Rendering.Vulkan

// Instance, device and runtime (see "Device Creation and Initialization")
let app = new HeadlessVulkanApplication(DebugLevel.Normal)
let runtime = app.Runtime

// Rest same as GL (IRuntime is backend-agnostic)
let fboSig = runtime.CreateFramebufferSignature(...)
let effect = effect { ... }
let ro = RenderObject()
// ...
```

### Pattern 3: Switching Between Backends at Runtime

```fsharp
type BackendType = GL | Vulkan

let createRuntime (backend: BackendType) =
    match backend with
    | GL ->
        let app = OpenGlApplication()
        app.Runtime :> IRuntime
    | Vulkan ->
        let app = new HeadlessVulkanApplication(DebugLevel.None)
        app.Runtime :> IRuntime

// Code using `runtime` works with both
let runtime = createRuntime GL
let buffer = runtime.CreateBuffer(size, usage, storage)
```

---

> Dual runtime is advanced; most applications use a single backend.

## 9. Dual Runtime Management

Run OpenGL and Vulkan simultaneously for hybrid rendering:

```fsharp
// Create both runtimes
let glApp = new OpenGlApplication()
let glRuntime = glApp.Runtime

let vkApp = new HeadlessVulkanApplication()
let vkRuntime = vkApp.Runtime

// Check Vulkan capabilities
if vkRuntime.SupportsRaytracing && vkRuntime.MaxRayRecursionDepth >= 30 then
    // Use Vulkan for raytracing
    let raytracingTask = createRaytracingTask vkRuntime scene
    // Use GL for rasterization
    let rasterTask = createRasterTask glRuntime scene
    // Combine outputs...
else
    vkApp.Dispose()  // Fall back to GL-only
```

Use cases:
- Vulkan raytracing + GL rasterization
- Feature detection and graceful fallback
- Resource sharing between backends (advanced)

---

## 10. Reversed Depth Configuration

Improves depth precision for large scenes:

```fsharp
// Configure before runtime creation
RuntimeConfig.DepthRange <- DepthRange.ZeroToOne

// Create runtime
let app = new OpenGlApplication()

// Use reversed projection matrix
let reversedProj =
    Frustum.perspective fov aspect 0.1 10000.0
    |> Frustum.projTrafoReversed  // Near=1, Far=0

// Depth test must be Greater (not Less)
scene
|> Sg.depthTest (AVal.constant DepthTest.Greater)
```

Benefits:
- Better precision at distance (exponential distribution)
- Reduces z-fighting in large scenes
- Required for planetary/architectural scales

Shader implications:
- Depth comparison reversed
- `gl_FragCoord.z` range is [1, 0] not [0, 1]

---

## 11. RuntimeConfig Reference

Two modules, `Aardvark.Rendering.GL.RuntimeConfig` and `Aardvark.Rendering.Vulkan.RuntimeConfig`; configure before creating a runtime:

| Setting | Default | Purpose |
|---------|---------|---------|
| `DepthRange` (both) | `MinusOneToOne` | Depth buffer range (`ZeroToOne` for reversed depth) |
| `MajorVersion`, `MinorVersion` (GL) | 4.6 (4.1 on macOS) | First GL version to probe |
| `NumberOfResourceContexts` (GL) | 2 | Parallel resource creation contexts |
| `RobustContextSharing` (GL) | true | Serialize context creation for drivers with sharing problems |
| `AllowConcurrentResourceAccess` (GL) | false | Thread-safe resource access |
| `SyncUploadsAndFrames` (GL) | false | Sync texture uploads with frames |
| `SuppressSparseBuffers` (GL) | false | Disable sparse buffer extensions |
| `PreferHostSideTextureCompression` (GL) | true | CPU-side texture compression |
| `SuppressUpdateAfterBind` (Vulkan) | false | Disable update-after-bind descriptors |
| `UnboundedArrayCapacity` (Vulkan) | 4096 | Capacity of an unbounded sampler or storage-buffer array, clamped to the device's per-stage limit; a longer array fails to bind. The clamped value is reported through `IRuntime.MaxUnbounded*ArrayElements` |

```fsharp
// Example: High-performance configuration
RuntimeConfig.DepthRange <- DepthRange.ZeroToOne
RuntimeConfig.NumberOfResourceContexts <- 2
RuntimeConfig.AllowConcurrentResourceAccess <- true
RuntimeConfig.SyncUploadsAndFrames <- false
RuntimeConfig.SuppressSparseBuffers <- true
```

---

## 12. Gotchas

| # | Issue | Fix |
|---|-------|-----|
| 1 | Context Binding (GL) | Call `runtime.ContextLock` before GL operations |
| 2 | VAO Invalidation (GL) | VAOs per-context; call `hglCleanup` on context destroy |
| 3 | GLVM Init Order (GL) | `vmInit()` after GL context is current, not before |
| 4 | Vulkan Pipeline Overhead | Call `PrepareEffect` at init, not in render loop |
| 5 | Depth Range Mismatch | GL: [-1,1]→[0,1]; Vulkan: [0,1] directly; mixing causes z-fighting |
| 6 | SPIR-V Reflection (Vulkan) | Missing uniforms cause silent binding failures |
| 7 | Descriptor Set Reuse (Vulkan) | Allocate per-instance if resources differ per frame |
| 8 | GL State Tracking Gaps | Reset state if mixing manual GL calls with GLVM |
| 9 | Missing Validation (Vulkan) | Enable `VK_LAYER_KHRONOS_validation` in debug builds |
| 10 | Shader Compile Timing | Lazy compile on first use; precompile for consistent frame times |
| 11 | Dual Runtime Disposal | Dispose unused runtime immediately to free GPU memory |
| 12 | RuntimeConfig Timing | Set before creating runtime; frozen after constructor |
| 13 | Reversed Depth | Use `DepthTest.Greater` not `Less` when reversed depth enabled |
| 14 | Specialization Constants (Vulkan) | Compiled asynchronously; the first frames use the shader defaults, and each distinct value set is a full pipeline compile |

---

## 13. See Also

- **RENDER-CORE.md** — Core `IRuntime`, `IBuffer`, `ITexture`, `RenderObject` interfaces
- **NATIVE.md** — GLVM/VKVM internals, P/Invoke patterns, native build process
- **APPLICATION.md** — Windowed app integration, context creation, GLFW/WPF/WinForms
- **SG-CORE.md** — Scene composition with Sg.*
- **SG-SEMANTICS.md** — FShade effect composition
