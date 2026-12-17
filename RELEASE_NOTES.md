### 5.7.0-prerelease0053
- Updated to FShade 5.8
- Added order-independent transparency for render objects with `IsTransparent` set. `IRuntime.CompileRender` takes an optional `Transparency`: `Auto` (default), `WeightedBlended`, `ABuffer` (requires fragment shader interlock) or `None`. The environment variable `AARDVARK_OIT` (`auto`, `wb`, `abuffer` or `off`) overrides it.
- Added specialization constants via the FShade `SpecializationConstant` scope, supplied like uniforms. Vulkan compiles specialized pipelines in the background and uses the unspecialized pipeline until they are ready. GL uses an ordinary uniform block.
- Added `EnvVar` with a documented property for each environment variable read by the libraries, which can also be set programmatically.
- Added `IRuntime` capability queries: `SupportsMultiDrawIndirectDrawId`, `SupportsUnboundedSamplerArrays`, `SupportsShaderFloat64`, `FragmentShaderInterlock`, `MaxStorageBufferBytes`, `MaxUnboundedSamplerArrayElements` and `MaxUnboundedStorageBufferArrayElements`.
- Added `SignatureDependentRenderObject`, which creates its render objects once the framebuffer signature is known, and `ActivationRenderObject`, which only tracks when it enters and leaves render tasks.
- Added an `IBufferRuntime.Copy` overload for copying multiple regions at once.
- Added `IBufferRuntime.GetMappedPointer` for host-visible buffers (always zero on GL).
- Added `AdaptiveBuffer.ResizeInPlace` for resizing a buffer while it is being evaluated.
- The general texture download supports depth and stencil textures (float32 and int32 gray data).
- Compressed uploads accept windows that end at a partial edge block.
- `ComputeCommand.DispatchIndirect` takes an `IBufferRange` instead of a buffer and an offset.
- `ITextureRuntime.DownloadDepth` and `DownloadStencil` take a `NativeMatrix` target; the `Matrix` overloads are extension methods.
- `IRuntime.ShaderCachePath` is a `string` instead of an option, null or empty disables the on-disk shader cache.
- Uploads to depth, stencil and depth-stencil textures or non-color aspects throw an `ArgumentException`; fill such textures by rendering or clearing.
- Running or updating a disposed compute or raytracing task throws an `ObjectDisposedException`.
- Moved `MultimediaTimer` from `System.Threading` to `Aardvark.Rendering`. `Trigger` uses a high-resolution waitable timer on Windows instead of the deprecated `timeSetEvent`, ticks on a fixed schedule on all platforms, wakes waiting threads when disposed and stops its worker thread.
- Removed unused types: `DrawCallSet`, `Trie` and `ILinked`.
- Removed the obsolete `CreateTextureAttachment` extension methods (use `GetOutputView`) and `ColorMask.ofWriteSet`.
- Fixed stencil downloads into an existing matrix writing only the low byte.
- Fixed `SingleValueBuffer.create` failing for values of reference types, which broke scene graphs of indexed geometries with such single attributes even if unused.
- [Sg] Added GPU heap rendering for scenes with many objects: `Sg.heap` and `Heap.ofRenderObjects` collapse render objects into a few indirect multi-draws with per-object data in GPU memory, allocated from a `HeapStorage` (see `runtime.CreateHeapStorage`). Intended for Vulkan.
- [Sg] Added `Sg.transparent` and `Sg.opaque` to mark objects for order-independent transparency, and `Sg.compile'` to select the technique.
- [Sg] Scene graph nodes create render objects directly via `IRenderSg` instead of the attribute grammar, which makes compiling large scenes several times faster. Set the environment variable `AARDVARK_LEGACY_SG` to `1` to use the attribute grammar.
- [Sg] `Sg.colorOutput` and `Sg.writeBuffers` (and their non-adaptive variants) accept any sequence instead of a `Set`.
- [Sg] Removed unused `ConcurrentDeltaQueue` (and its variants), the `StepwiseProgress` and `StepwiseQueueExection` modules, and the obsolete `IndexedGeometry.Flat`.
- [Sg] Fixed `Has<Name>` uniforms always being false for vertex and instance attributes.
- [GPGPU] Fixed missing memory barriers in `RadixSort`, image scans and `JpegCompressor` that could lead to wrong results on GL.
- [Vulkan] Added support for unbounded sampler and storage buffer arrays, with the capacity set by `RuntimeConfig.UnboundedArrayCapacity`.
- [Vulkan] Added support for fragment shader interlock (`VK_EXT_fragment_shader_interlock`).
- [Vulkan] Added support for `RuntimeCommand.Dispatch`.
- [Vulkan] Added support for binding buffer ranges as storage buffers and vertex attributes. Previously, the whole buffer was bound.
- [Vulkan] Added the environment variable `AARDVARK_VULKAN_DEVICE` to select the physical device (`integrated`, `discrete` or part of a device name). Custom choosers can opt out with `DeviceChooser.AllowEnvironmentOverride`.
- [Vulkan] Added the environment variable `AARDVARK_VULKAN_LIBRARY` to select the Vulkan library.
- [Vulkan] Added the environment variable `AARDVARK_VULKAN_INLINE_COMMANDS` to avoid secondary command buffers in render, compute and raytracing tasks (always the case for MoltenVK).
- [Vulkan] Added `Device.GetMemoryStatistics` ([#264](https://github.com/aardvark-platform/aardvark.rendering/issues/264)).
- [Vulkan] Added `PhysicalDevice.TryGetImageFormatProperties`.
- [Vulkan] Presentation with vsync prefers FIFO over Mailbox, which caps the frame rate.
- [Vulkan] Reduced allocations per frame and unnecessary re-recording of command buffers.
- [Vulkan] Improved descriptor pool management.
- [Vulkan] Framebuffer copies use image copies instead of blits when attachments match in size and format, so depth-stencil attachments copy where blitting them is unsupported (e.g. D32_SFLOAT_S8_UINT on RADV). Blits and resolves now fail with a clear error when the format does not support them.
- [Vulkan] Time queries return zero and log a warning if the graphics queue does not support timestamps.
- [Vulkan] Removed the obsolete `PhysicalDevice.GetFormatFeatures` and `Surface.Size`, `MinSize` and `MaxSize`. `Swapchain.create` requires a size and replaces `create2`.
- [Vulkan] Fixed hangs, crashes and corrupted uploads with MoltenVK.
- [Vulkan] Fixed `PreferMoltenVK` removing all other libraries instead of trying MoltenVK first.
- [Vulkan] Fixed framebuffer copies of multisampled attachments.
- [Vulkan] Fixed sample shading not being enabled for fragment shaders with per-sample inputs, e.g. `gl_SampleID` was constant.
- [Vulkan] Fixed invalid component swizzle of single-channel storage images.
- [Vulkan] Fixed stale descriptors when an input changes while a descriptor set is released.
- [Vulkan] Fixed pipeline statistics being reported as supported if the device features are not enabled.
- [Vulkan] Fixed wrong `dmat4` values read from storage buffers on NVIDIA.
- [Vulkan] Fixed resources of raytracing tasks being released before the commands have finished.
- [Vulkan] Fixed missing output of `Debug.Printfn` in shaders when the debug report verbosity is below `Information` (e.g. `DebugConfig.Minimal`).
- [GL] Added support for storage images in graphics pipelines.
- [GL] Added `Context.HasExtension`.
- [GL] Added `DebugConfig.Robustness` for robust GLFW contexts, off by default. GLFW contexts were robust before and no longer are.
- [GL] Renamed `ErrorFlagCheck` to `ErrorReporting` (values renumbered) and added `ErrorReporting.Ignore` (no error checks, regular context). GLFW requests a no-error context only for `Disabled` without debug output and robustness, and the context probes now check the created context. Removed `RuntimeConfig.AllowNoErrorContext`.
- [GL] Replaced `RuntimeConfig.UsePixelBufferObjects` with the environment variable `AARDVARK_GL_PIXEL_BUFFERS` (`on`, `pack`, `unpack` or `off`).
- [GL] Removed the `forceNvidia` parameter of `OpenGlApplication`. The NVIDIA GPU is forced by default, set the environment variable `AARDVARK_GL_NO_FORCE_NVIDIA` to `1` to prevent it.
- [GL] Removed the `shaderCachePath` parameter of `OpenGlApplication`, set `Runtime.ShaderCachePath` instead.
- [GL] Binding a buffer range that does not cover the whole buffer throws an exception instead of binding the wrong data.
- [GL] Shader compilation tells FShade which GLSL extensions the context supports, so no `#extension` directives are emitted for unsupported ones.
- [GL] Removed unused `SparseGeometryPool`, `ResizeGeometryPool` and `Config.Samples`.
- [GL] Fixed storage image bindings of array, cube and 3D textures exposing only their first layer or z-slice to shaders.
- [GL] Fixed downloads of compressed texture windows that end at a partial edge block.
- [GLFW] Replaced the `hideCocoaMenuBar` parameter of applications with the environment variable `AARDVARK_GLFW_HIDE_COCOA_MENU_BAR`.
- [GLFW] Renamed `Window.Fullcreen` to `Window.Fullscreen`.
- [Application.WPF.GL] Replaced `Config.useSharingControl` with the optional `controlKind` parameter of `OpenGlApplication`.
- [Application.WPF.GL] Fixed `ThreadedRenderControl` not stopping its render thread when disposed.

### 5.7.0-prerelease0001
- [Vulkan] Reworked loading of Vulkan library
- [Vulkan] Added support for MoltenVK
- Added ComputeCommand.SetConstantCmd
- Added ComputeCommand.DispatchIndirectCmd

### 5.6.14
- [GL] `LodRendererStats.converged` is now cleared with the input change itself; in 5.6.13 it could stay true for a few milliseconds after a camera change.

### 5.6.13
- [GL] Added `LodRendererStats.converged`: true when the last frame showed everything the current inputs ask for. Breaking only for code that constructs the record.

### 5.6.12
- Fixed adaptive textures and texture arrays to clean up newly created handles when assigning their debug name fails.
- Reject negative memory-manager resize sizes before changing allocations, preserving live blocks and neighboring payloads.
- Preserve all scenes and commands from consumable sequences by snapshotting render-command inputs eagerly in a single pass.
- [VR] Update to Unofficial.OpenVR 2.0.0
- [Vulkan] Update to VMA 3.5.0
- [GL] Properly handle dedicated allocations when importing external memory
- [GL] Add `Context.DriverUUID` and `Context.DeviceUUIDs`

### 5.6.11
- Update to .NET 10
- Fixed `LockedSet.Clear` to clear the current backing store after acquiring its monitor without modifying batches detached by `GetAndClear`.
- Fixed `ConcurrentDeltaPriorityQueue` to dequeue minimum priorities, ignore zero-count batches without evaluating priorities, preserve coalesced count partitions, and release its monitor when dequeue fails.
- Fixed colored resource locks to balance lifecycle callbacks, restore nested ownership safely under contention ([#137](https://github.com/aardvark-platform/aardvark.rendering/issues/137))
- Fixed adaptive buffer resize failures to dispose uncommitted handles, retain previous storage, and retry changed sizes after failed immediate materialization.
- Fixed adaptive framebuffer cubes to retain completed face/mip handles after initial materialization failures, retry missing slots, and release partially created cubes safely.
- Fixed subdivision-sphere wireframes to emit every undirected mesh edge exactly once.
- [Sg] Added primitives for wireframe spheres
- [Application] Do not dispose application provided via `RenderConfig`
- [Application] Reduce stereo rendering memory consumption
- [GLFW] Only invoke `SwapInterval` for OpenGL windows
- [GLFW] Remove window as parent when disposed
- [GLFW] Make window disposal synchronous

### 5.6.10
- Fixed adaptive texture-attachment size metadata to track the selected mip level and texture changes rather than reporting the base-level extent.
- Fixed geometry unions to concatenate only live per-vertex attribute prefixes, preventing trailing padding from becoming another operand's vertex data.
- Fixed struct-uniform property getters to use value-type addresses without boxing, while preserving reference getter dispatch and field access.
- Enforced overflow-safe logical bounds for buffer-range transfers and vector slices, including empty and reversed views.
- Prevent signed-integer overflow from bypassing shared texture slice, mip-level, and window bounds validation ([#143](https://github.com/aardvark-platform/aardvark.rendering/issues/143)).
- Fixed BC1/BC2/BC3 encoding to preserve color variation when the initial endpoint-estimation direction lies in the covariance matrix's nullspace.
- Fixed BC2/BC3 decoding for ascending or equal RGB endpoints by always using the four-color palette.
- Fixed BC volume layout and DDS mip payloads (#171)
- Fixed adaptive texture and texture-array replacement failures to forget successfully disposed handles, preventing their reuse or repeated disposal during retries and release.
- Fixed line and triangle strip conversion to preserve source geometries and handle empty or underfilled strips.
- Fixed orthographic picking to use parallel unit rays from pixel positions on the near plane rather than the camera location.
- Fixed `BufferView.getCount` and automatic draw counts to honor byte strides, count only complete elements, and return zero for exhausted storage.
- Fixed `Task.bind` to complete when its mapping function throws synchronously or returns a null task.
- Made `ManagedBuffer` range filling overflow-safe.
- Fixed `Trie` preorder links for prefix and sibling updates, while preserving comparer and insertion ordering. Replaced, removed, and cleared `Trie` values are now detached cleanly from their trie-owned links.
- Fixed indirect draw array/list/sequence range validation to reject integer overflow while preserving exact-end empty ranges and array reuse.
- Fixed array/span buffer creation to release newly allocated buffers when initial upload fails.
- Fixed `Arr` uniform writes to truncate surplus values, zero-fill missing target storage, and remain within shader-array bounds.
- Fixed phi/theta sphere tessellation to keep latitude rings between the explicit poles, eliminating degenerate triangles and zero-length wire segments without changing output counts.
- Fixed `ChunkedMemoryManager` reallocation of freed handles to adopt replacement backing storage while preserving the caller's block identity.
- Made `ChunkedMemoryManager` frees idempotent under contention, preventing duplicate waiters from retiring backing chunks that still contain live allocations.
- Fixed `MemoryManager` and `ChunkedMemoryManager` shrinking to update the surviving block size before releasing its tail, preventing overlapping reported live ranges.
- Made array-backed ray-tracing geometry subranges overflow-safe and restricted the all-remaining sentinel to -1; `Box3d` bounding-box subranges now convert only selected elements into compact storage.
- Amortized `ASet.compact` storage resizing without retaining removed keys (#173)
- [Sg] Build line and triangle attributes in one source pass without per-primitive temporary arrays (#177)
- [Sg] Separate weak buffer-cache representations and atomically publish concurrent misses (#180)
- [Sg] Correct tapered-cylinder and cone side normals while reducing normal-buffer allocation (#186)
- [Sg] Fixed automatic picking to honor `DrawCallInfo` ranges and indexed `BaseVertex` offsets.
- [Sg] Made render-object bounding-box caching caller-scope aware, fixing reused render-object sets beneath distinct transforms while retaining weak, allocation-free cache hits.
- [Text] Make ShapeList.concat linear while preserving layout and enumeration semantics (#175)
- [Application] Fix camera orbiting around nonzero world-space centers and avoid an intermediate view (#42)
- [Application] Cancel held keyboard and mouse input on focus loss without generating click gestures or preserving double-click history.
- [GL] Explicitly disable GL_EXT_debug_printf

### 5.6.9
- [GLFW] Hide the macOS dock icon by default. It appears when `Run()` is invoked, eliminating the need to explicitly set `hideCocoaMenuBar` for offscreen applications.

### 5.6.8
- [Application] Added support for up to 8 mouse buttons
- [Application] Prevent consecutive double-click events from `EventMouse` to align behavior with Windows Forms
- [Application.WinForms] Reset mouse and keyboard state on focus loss to prevent stuck keys and buttons

### 5.6.7
- [Application.WinForms] Prevent `PreviewKeyDown` from sending `KeyDown` events for arrow keys

### 5.6.6
- [GL] Added `Context.GetDebugMessages`
- [GL] Added `Context.OnDispose`
- [GL] Represent `NullTexture` with a proper texture object instead of a texture with handle 0
- [GL] Removed warnings produced by `StreamingTexture`
- Fixed `CreateTexture` validation to require positive sizes

### 5.6.5
- Fixed support for 64-bit attributes and uniforms
- Fixed various issues with `GlobalBoundingBox` and `LocalBoundingBox`. Both attributes are now equivalent.
- Fixed `PickObjects` attribute for render nodes with `TriangleStrip` and `TriangleAdjacencyList` topologies
- Added `PickTree` intersection methods using `ValueOption` rather than `Option`
- Made `IBuffer.ToArray` and `BufferView.download` robust to out-of-range arguments
- [Sg] Fixed broken Ag rule for `FaceVertexCount`
- [Sg] Added `rotation` and `rotation'`
- Replaced `Marshal.Copy`/`Marshal.Set` calls in `UniformWriters.NewWriters` with managed `Buffer.MemoryCopy`/`Span<byte>.Clear` so wasm builds (which lack `msvcrt.dll`/`libc`) can write array uniforms

### 5.6.4
- [GL] Dispose MultimediaTimer in LodRenderer to avoid resource exhaustion
- [GL] Fixed M22f, M23f, M33f geometry attributes in LodRenderer

### 5.6.3
- [Vulkan] Improved handling of unavailable or disabled features
- [Vulkan] Added missing synchronization for buffer uploads
- [Vulkan] Query format properties on demand
- [Vulkan] Removed logging of shader interface
- [Application] Dispose window when using `show` builder
- [Application.OpenVR.GL] Fixed `samples` parameter of `OpenGlVRApplicationLayered` constructor being ignored
- [Application.OpenVR.GL] Fixed copy for non-multisampled framebuffers
- [Sg] Added `Sg.uniforms`

### 5.6.2
- Added support for enum types as vertex and instance attributes
- Implemented download / upload for PixImage as 3D slices
- Improved support for non-2D framebuffer outputs
- [GL] Create debug context when debug output is enabled
- [GL] Fixed issue with clearing textures with unsigned integer formats
- [Vulkan] Fixed regression with swapchain creation

### 5.6.1
- [GeometryPool] culling shader workaround (FShade write bug)
- [Vulkan] Fixed swapchain creation for Wayland
- [GLFW] Avoid printing error due to unsupported window icon

### 5.6.0
- https://github.com/aardvark-platform/aardvark.rendering/wiki/Aardvark-Rendering-5.6-changelog

### 5.6.0-prerelease0010
- Changed `DrawCalls.Direct` from list to array
- Reworked `BufferView` constructors
- Reworked `TexureParams` as enum and improved documentation
- Added size and format validation for `PixTexture2d` and `PixTextureCube`
- Added offset parameter for indirect buffers
- Added framebuffer clear extensions
- Added support for dynamic viewport and scissor
- Added `discardOnResize` parameter for AdaptiveBuffer
- Added support for color-based vertex attributes
- Added Aardvark.Rendering.ImGui
- [Raytracing] Reworked `GeometryMode`
- [Raytracing] Added comments and overloads for geometry-related types
- [Sg] Fixed automatic computation of `FaceVertexCount`
- [Sg] Added `Sg.indirectDraw'`
- [Vulkan] Fixed interleaved attributes
- [Vulkan] Improved detection of debug printf messages
- [Vulkan] Disabled render task recompilation message for `DebugLevel.Normal`
- [Vulkan] Fixed computation of shader file cache name
- [GL] Deleted old render task implementation
- [GL] Fixed handling of nested runtime commands
- [GL] Fixed `AbstractRenderTask.HookRenderObject` with render commands

### 5.6.0-prerelease0009
- [Vulkan] Fixed memory leaks related to cstr
- [Vulkan] Added micromap pipeline creation flag
- [Application.Utilities] Removed preventDisposal parameter in ISimpleRenderWindow.Run

### 5.6.0-prerelease0008
- [Vulkan] Fixed case names of enums with a version suffix
- [Vulkan] Added support for opacity micromaps
- [Vulkan] Improved detection of debug printf messages
- [Vulkan] Added AdaptiveBoundingBoxes.FromCenterAndRadius
- [Vulkan] Added unmanaged constraints for TraceObject methods

### 5.6.0-prerelease0007
- [Vulkan] Added check if color attachment supports blending
- [Vulkan] Added ValidationLayerConfig.RaytracingValidation
- [Vulkan] Added support for custom sampler border colors
- [Vulkan] Added support for acceleration structure compaction
- [Vulkan] Renamed RaytracingSceneDescription to RaytracingScene
- [Vulkan] Fixed compatibility check for acceleration structure updates

### 5.6.0-prerelease0006
- Added IRuntime.SupportsPositionFetch and SupportsInvocationReorder
- [Vulkan] Added support for VK_NV_ray_tracing_invocation_reorder
- [Vulkan] Added support for VK_NV_ray_tracing_validation
- [GPGPU] Fixed FShade-related issue in Jpeg compressor

### 5.6.0-prerelease0005
- Updated FShade to 5.7.0-prerelease0003

### 5.6.0-prerelease0004
- Changed type of Handle property in resource interfaces to uint64
- Removed obsolete code
- Removed RenderTask.cache and RenderTask.postProcess
- Changed return type of IUniformProvider.TryGetUniform and IAttributeProvider.TryGetAttribute to ValueOption
- Changed return type of IGeometryPool.TryGetBufferView to ValueOption
- Replaced CreateTextureAttachment() with GetOutputView()
- Removed INativeBuffer Pin() and Unpin()
- Optimized constant path in IManagedBuffer.Add
- Added IBuffer.ToArray
- [ManagedPool] Reworked handling of attribute dictionaries (PooledGeometry is removed)
- [ManagedTracePool] Added uniform provider for storage buffers
- [Raytracing] Various optimizations and API adjustments
- [Raytracing] Added IndexType.Int16 and IndexType.Int32
- [GL] Removed Type.GLSize

### 5.6.0-prerelease0003
- Added validation for framebuffer signatures of prepared render objects
- Added debug labels for render tasks, textures, buffers, and render buffers
- [Vulkan] Fixed reference counting in device token
- [Vulkan] Fixed alignment and size issues with empty buffers
- [Vulkan] Added debug config flag for generating shader debug info
- [Vulkan] Replaced obsolete VK_EXT_validation_features with VK_EXT_layer_settings
- [Vulkan] Fixed ImageSamplerArrayResource leaking deltas
- [GL] Removed UnmanagedFunctions.wrap usage

### 5.6.0-prerelease0002
- Switched to Aardvark.Data.Assimp
- [Vulkan] Fixed infinite recursion in external memory allocation
- [Vulkan] Removed warning when allocating external memory fails
- [Vulkan] Made ILogger and Logger internal
- [Vulkan] Added device chooser API
- [Vulkan] Fixed raytracing buffer alignment issues
- [Sg] Fixed issue with multiple dynamic sampler states
- [Sg] Simplified samplerState applicator

### 5.6.0-prerelease0001
- [Vulkan] Improved queue submission
- [Vulkan] Integrated VMA for memory management

### 5.5.17  
- [GL] fixed quadbuffer stereo rendering
- [GL] Fixed blend modes not being toggled properly per attachment
- [Vulkan] Fixed VK_ERROR_OUT_OF_POOL_MEMORY error on some platforms when using raytracing
- [Vulkan] Added check for format features when creating a render pass

### 5.5.16
- now using `glEnablei/glDisablei` for BlendModes.

### 5.5.15
- updated package FSharp.Data.Adaptive 1.2.19
- Improved error reporting for buffer creation and updating
- [Vulkan] Respect export flag for empty buffers
- [Vulkan] Print detailed memory information when allocation fails (uses VK_EXT_memory_budget if available)
- [Vulkan] Avoid passing VkExportMemoryAllocateInfo when not exporting memory
- [Vulkan] Added Device.PrintMemoryUsage()

### 5.5.14
- updated dependency FSharp.Data.Adaptive 1.2.19
- [Vulkan] Changed config location of device chooser to Aardvark cache directory
- Added DownloadDepth() and DownloadStencil() overloads for IBackendTexture with an explicit target parameter
- Fixed simpleLighting and stableLight shaders to use ambient term
- Fixed race conditions with compact buffers and Vulkan image sampler arrays
- Improved error reporting for null values as textures

### 5.5.13
- [OpenGL/WPF/ThreadedRenderControl] re-activate classic render control

### 5.5.12
- [OpenGL/WPF/ThreadedRenderControl] frame throttle

### 5.5.11
- [LodTreeNode] uniforms concurrent access fix

### 5.5.10
- [OpenGL/WPF/ThreadedRenderControl] fixed resize

### 5.5.9
- [OpenGL/WPF] Threaded rendering control

### 5.5.8
- MultiTreeNode: fixed picking

### 5.5.7
- LodTreeNode: added MultiTreeNode support

### 5.5.6
- [Assimp] Animations: fixed quaternion interpretation

### 5.5.5
- OpenGL/WPF control uses tasks for rendering (avoiding stack-inlining due to STAThread)

### 5.5.4
- OpenGL/WPF control uses `OnPainRender` again

### 5.5.3
- OpenGL/WPF control no longer uses `OnPainRender` by default

### 5.5.2
- added PoolGeometry as alternative to ManagedPool with SymbolDict (more efficient attribute lookups)
- added reference equality check to BufferView Equals
- using SortedSetExt value option methods
- avoid exception in upload/download/write when count=0
- marked MemoryManagementUtilities.FreeList as obsolete (duplicate of Aardvark.Base FreeList)
- updated Aardvark.Base to 5.3.5
- updated Aardvark.Build to 2.0.2
- updated aardpack to 2.0.3

### 5.5.1
- Improved adaptive converter caching
- Optimized GCHandle.Alloc usage
- [Assimp] Fixed remap.xml for Linux
- [GL] Optimized construction of attribute bindings
- [Text] Use FramebufferLayout as surface cache key
- [Text] Added type aliases

### 5.5.0
- https://github.com/aardvark-platform/aardvark.rendering/wiki/Aardvark-Rendering-5.5-changelog

### 5.5.0-prerelease0002
- Renamed `PixImageCube` to `PixCube`
- Renamed `Aardvark.SceneGraph.IO` to `Aardvark.SceneGraph.Assimp`

### 5.5.0-prerelease0001
- Initial prerelease

### 5.4.12
- [GL] Fixed potential memory leak after ContextHandle is disposed
- Optimized generic dispatch
- Fixed potential leaks with ConcurrentDictionary.GetOrAdd

### 5.4.11
- [Application.WPF.GL] SharingRenderControl implementation now uses Silk.NET.Direct3D9 instead of SharpDX
- Removed SharpDX dependency
- Re-added dynamic shader caches
- Fixed multi-threading issue in PrimitiveValueConverter
- [Sg] Use single value attributes for IndexedGeometry
- [IndexedGeometry] Fixed Union() and added ToIndexed() overload
- [IndexedGeometry] Added overload Clone() for deep copy

### 5.4.10
- [OpenVR] changed GL texture submit to 2 textures (previously side by side, issue with Quest 3)
- [GL] Improved querying of supported sample counts
- [GL] Fixed double disposal of Context
- [GLFW] Fixed OpenTK context interop
- [Vulkan] Fixed conservative raster validation error

### 5.4.10-prerelease0006
- rebuild glvm for ARM64

### 5.4.10-prerelease0005
- [Text] added option to disable sample shading

### 5.4.10-prerelease0004
- [GL] added flag to disable multidraw (experimental)

### 5.4.10-prerelease0003
- [FontResolve] fixed null family name failure

### 5.4.10-prerelease0002
- [PathSegment] minor fixes

### 5.4.10-prerelease0001
- [Text] improved Font resolver for Windows and MacOS
- [PathSegment] fixed several PathSegment tools and added a few new ones

### 5.4.9
- [LodRenderer] Handle exceptions in background threads
- [GL] Implemented GLSL shader caches for platforms that do not support program binaries (e.g. MacOS)

### 5.4.9-prerelease0001
- [GL] experimental support for quad-buffer stereo(is back again?)

### 5.4.8
- [GL] Fixed locking order of GlobalResourceLock and context locks to avoid potential deadlocks
- [GL] Added workaround for layered rendering and GLSL < 430
- [GL] Made context creation and sharing more robust (see RuntimeConfig.RobustContextSharing)
- [GL] Improved disposal of ContextHandle
- [GLVM / VKVM] Updated ARM64 binaries
- [GLFW] Fixed context resource leaks
- [GLFW] Reset GetCurrentContext on disposal
- [WinForms / WPF] Removed double dispose of context

### 5.4.7
- Fixed Frustum.withAspect and Frustum.withHorizontalFieldOfViewInDegrees
- [GL] Fixed InvalidEnum error due to GL_POINT_SPRITE
- [GL] Removed validation via proxy textures (resulted in errors on AMD with multisampled textures)
- [GL] Removed swizzle for multisampled textures (not supported)
- [GL] Added simple parameter device limit checks for textures and renderbuffers
- [GL] Improved texture memory usage tracking
- [GL] Made retrieval of program binaries more robust
- [GL] Improved driver information and error formatting
- [GL] Disabled Dispose() for Program
- [GL] Fixed resource leaks in ContextHandleOpenTK.create
- [GL] Fixed ComputeCommand.SetBufferCmd
- [GL] Fixed issue with texture targets and multisampling
- [Vulkan] Fixed swapchain creation if maxImages is zero
- [Vulkan] Fixed issue with image format queries and external memory
- [Vulkan] Improved error formatting
- [GLFW] Use no error context only when indicated by debug config
- Added IRenderTask.GetRuntime() and IRenderTask.GetFramebufferSignature()

### 5.4.6
- [ContextHandles] GL.Enable(EnableCap.PointSprite)
- [ManagedPool] Avoid evaluating draw call set if not active
- Fix BlendMode.Blend source alpha factor

### 5.4.5
- [GeometryPool] Fixed wrongly disposed shader caches

### 5.4.4
- Exceptions are caught and logged when updating shaders with the debugger
- [GL] Fixed resource management issue with compute shaders and shader debugger, resulting in invalid operation errors
- [GL] Fixed issue with preparing exported buffers
- [GL] Print before debugger break in DebugCommandStream
- [Vulkan] Fixed validation error related to memory export

### 5.4.3
- Updated to FShade 5.5
- Added support for debugging raytracing effects and compute shaders with the FShade ShaderDebugger
- Fixed issues with dirty sets in OrderedCommand (GL / Vulkan)
- [GL] Increased verbosity level of outdated resource warning
- [GL] Improved warning about missing internal format query support 

### 5.4.2
- [Vulkan] Fixed issue in SBT update
- [Sg] Added C# Surface overload
- Improved shade compile error reporting and code printing

### 5.4.1
- Fixed net6.0 target for WinForms and WPF

### 5.4.0
- https://github.com/aardvark-platform/aardvark.docs/wiki/Aardvark-Rendering-5.4-changelog

### 5.4.0-prerelease0004
- Renamed NewInputBinding to CreateInputBinding
- Reverted renaming of provider ofDict methods
- Restored IAttributeProvider.All
- Added Signature property to ManagedPool and ManagedTracePool
- Added obsolete extensions for renamed buffer copy methods
- [GL] Removed duplicate context tracking
- [Vulkan] Fixed aspect for depth / stencil samplers
- [Vulkan] Fixed shader stage computation for dynamic effects

### 5.4.0-prerelease0003
- Restored IComputeRuntime.ContextLock

### 5.4.0-prerelease0002
- Added validation for sampler state translation
- Added texture filter reduction
- Added Blit, reworked Copy and ResolveMultisamples
- [GL] Added RuntimeConfig.AllowConcurrentResourceAccess
- [Vulkan] Fixed issue with concurrent eager destroy

### 5.4.0-prerelease0001
- Initial prerelease for 5.4

### 5.3.8
- [GL] Fixed update issues with OrderedCommand

### 5.3.7
- Various optimizations
- Added RenderTask.renderTo variants with adaptive clear values
- Fixed RenderPass.before to respect given order
- [AbstractRenderTask] Make Dispose mutually exclusive with Update and Run
- [GL] Fixed ObjectDisposedException related to invalid epilogue prev pointer
- [GLFW] Fixed vsync initialization
- [GLFW] Disabled unknown joystick axis warning
- [Vulkan] Fixed issue with pipeline statistics being wrongfully selected

### 5.3.6
- Opc: more robust patchhierarchy caching: https://github.com/pro3d-space/PRo3D/issues/283

### 5.3.5
- OpcPaths now more robust (images vs Images, patches vs Patches) - https://github.com/pro3d-space/PRo3D/issues/280
- Added support for loading mipmaps from file and stream textures
- Added RenderTask.renderToWithAdaptiveClear
- [Vulkan] Fixed synchronization issue with image and buffer uploads
- [Vulkan] Implemented direct texture and framebuffer clear
- [GL] Fixed issue with directly clearing depth-only textures

### 5.3.4
- Added default component swizzle that duplicates the red channel to the green and blue channels for grayscale formats
- [Application.Slim.GL] Fixed context initialization 
- [Vulkan] Fixed deadlock in concurrent descriptor set management

### 5.3.3
- Added union operation for IndexedGeometry
- Added IndexedGeometry primitives for arrows and coordinate crosses
- [Sg] Fixed and improved active flag cache
- [Vulkan] Fixed issue with logging shader cache reads

### 5.3.2
- [GL] Fixed access violation and other issues related to internal format queries
- [GL] Implemented shader caches for compute shaders
- [Vulkan] Implemented shader caches for raytracing shaders
- Improved error logging when shader cache access fails
- Reworked shader caches to use FShade-based interface serialization instead of FsPickler
- Made shader cache directory creation lazy

### 5.3.1
- Fixed export (sharing) bug on MacOS (pNext chain needs to be empty)
- Added hardware support validation for mipmap generation
- [GL] Fixed mipmap generation for compressed file and stream textures
- [GL] Fixed issue with compressed texture download
- [Vulkan] Implemented mipmap compressed PixTexture2d upload
- [Vulkan] Fixed prepare of Stream- / FileTexture with compression

### 5.3.0
- https://github.com/aardvark-platform/aardvark.docs/wiki/Aardvark-Rendering-5.3-changelog

### 5.3.0-prerelease0005
- Implemented debug configurations for enabling backend-specific debug features
- Added validation for color attachment formats when creating framebuffer signatures
- Added proper support for unsigned integer color attachments

### 5.3.0-prerelease0004
- [Vulkan] Implemented RaytracingTask.Update
- [Vulkan] Implemented CommandTask.PerformUpdate
- [Vulkan] Reworked resource manager to prevent disposal of resources in use
- [Vulkan] Use separate device tokens for graphics and compute families
- [Vulkan] Lock pending set during update loop of ResourceLocationSet
- [Vulkan] Added basic support for validation features
- [Raytracing] Fixed issue with acceleration structure building and device tokens
- [GL] Fixed memory usage tracking for imported resources
- Added IRenderTask.Update overloads
- Updated to FShade 5.3 prerelease

### 5.3.0-prerelease0003
- [Vulkan] Fixed issue with duplicate descriptor writes
- [Vulkan] Trim excess elements from image sampler array
- [Vulkan] Fixed extensions being wrongly reported as unavailable
- [Vulkan] Lock pending set during update loop of DescriptorSetResource

### 5.3.0-prerelease0002
- [Vulkan] Fixed issue in DescriptorSetResource related to nested dependencies
- [Vulkan] Reworked RaytracingTask to prevent unnecessary recompilation
- [Vulkan] Implemented update-after-bind descriptors to prevent recompilation of render tasks
- [Vulkan] Added RuntimeConfig.SuppressUpdateAfterBind
- [Vulkan] Fixed issues with dynamic image sampler arrays
- Implemented shrinking of AdaptiveCompactBuffer
- Fixed issue with addition and removal order in AdaptiveCompactBuffer
- Added IRaytracingTask.Update() overloads
- Changed parameter order of Sg.pool

### 5.3.0-prerelease0001
- Initial prerelease for 5.3

### 5.2.17
- Improved error handling of DDS parser
- [Sg] Added delay
- [Sg] Added reference counting for onActivation
- [Application.Slim] Fixed error code printing

### 5.2.16
- [Application.Slim.GL] Fix issue with sample count for non-multisampled windows

### 5.2.15
- Font constructor with System.IO.Stream

### 5.2.14
- Framebuffer Copy/ReadPixels 

### 5.2.13
- switched to aardvark.assembler

### 5.2.12
- reverted Vulkan queue creation
- enabled sharing extensions by default (windows/linux)

### 5.2.11
- disabled useNoError (linux intel, steamdeck compat)

### 5.2.10
- text rendering workaround linux(nvidia)

### 5.2.9
- Arch/Fedora working
- moved to Aardvark.Assembler

### 5.2.9-prerelease0002
- added missing FragmentProgram.Update

### 5.2.9-prerelease0001
- test release
- moved to Aardvark.Assembler

### 5.2.8
- fixed GLFW init problem

### 5.2.7
- [Vulkan] requesting all queues for device

### 5.2.6
- [Vulkan] updated vk.xml to latest version (1.3)
- [GL] improved error handling when retrieving uniforms
- [Sg] Fixed runtime-dependent texture caching
- [GL] Remove render task commands from dirty set

### 5.2.5
- [Text] Winding order of triangles is consistent, degenerated triangles get removed
- [Vulkan] Added image limits checks for layers, levels and size
- [GL] Added texture size limit checks
- [GLFW] Fixed issues with MacOS and other platforms with poor GL support

### 5.2.4
- [Vulkan] Implemented host-side texture compression
- Added RenderTo overloads with adaptive clear values
- Added checks for maximum multisamples when creating framebuffer signatures and textures
- Implemented PickObjects for RenderCommand
- [GLFW] Fixed issue with non-positive window size
- [GL] Fixed streaming texture issues
- [GL] Use RGB internal format for BGR texture formats
- [GLFW] Add hideCocoaMenuBar parameter

### 5.2.3
- [ManagedPool] Fixed memory leak
- Improved block compression decoding and copying
- [GL] Implemented host-side texture compression

### 5.2.2
- [GL] relaxed framebuffer signature compability requirements
- [Vulkan] using any compatible QueueFamily for CopyEngine

### 5.2.1
- implemented ARM64 assembler
- fixed issue with Retina displays
- [Vulkan] fixed issue with platforms not supporting queries
- [Vulkan] fixed issue with platforms not supporting geometry or tessellation shaders

### 5.2.0
https://github.com/aardvark-platform/aardvark.docs/wiki/Aardvark-5.2-changelog

### 5.2.0-prerelease0002
- improved C# interop for ClearValues
- added setter for Call of ManagedDrawCall
- made texture clear API consistent with framebuffer clearing

### 5.2.0-prerelease0001
- Initial prerelease for 5.2

### 5.1.22
- [ManagedPool] no removal of empty PoolNodes from set of RenderObjects: dependency on IndirectBuffer input was causing performance issues when marking/re-evaluating complete set of RenderObjects

### 5.1.21
- fixed ComputeShader problem in Vulkan

### 5.1.20
- deterministic Id for instanced-effects

### 5.1.19
- updated Base & FShade

### 5.1.18

- disabled multisampling for text outline - fix for https://github.com/aardvark-platform/aardvark.rendering/issues/86

### 5.1.17
- fixed package dependeny to FSharp.Data.Adaptive
- [Vulkan] fixed package dependency to GLSLangSharp
- [GL] implemented UploadBufferCmd and CopyImageCmd

### 5.1.16
- [GL] fixed IRuntime.Clear/ClearColor
- [Sg] added C# ColorOutput overload

### 5.1.15
- fixed GL compute shader image bindings

### 5.1.14
- switched to official AssimpNet

### 5.1.13
- updated mac glfw lib & option to control cocoa menu bar

### 5.1.12
- fixed texture download in absense of bufferstorage

### 5.1.11
- fixed osx64 glvm build

### 5.1.10
- fix for segfaults on GL without direct state access

### 5.1.9
- updated FSharp.Core >= 4.7.0
- updated to newest Base/FShade/Adaptive packages
- removed System.Reactive

### 5.1.8
- added argument validation for texture copying
- added argument validation for texture download and upload
- [GL] changed Shader caches to depend on context / runtime
- [GL] fixed copy of cubemaps
- [GL] fixed RenderingLock

### 5.1.7
- added types to specify clear values more easily
- added IRenderTask.RenderTo() overloads with clear values
- added RenderTask.render* variants with clear values
- added map and bind functions for IAdaptiveResource
- DepthTest.None and DepthTest.Always are no longer aliases (revert to < 5.1.0 behavior)
- fixed various bugs related to cube texture arrays
- texture creation functions now validate parameters
- [GL] fixed nop RenderingLock 
- [GL] render control size is ensured to be valid now
- [GL] fixed bug with draw buffers and prepared surfaces with signatures different from the render task
### 5.1.6
- reworked low-level texture API
- added functions for creating (adaptive) 1D and 3D textures
- removed IBackendTextureOutputView and BackendTextureOutputView
- fixed management and disposal of renderTo tasks
- proper out-of-date marking for adaptive resources
- reworked TextureFilter and SamplerState regarding anisotropic filtering
- [GL] fixed bug in Context.Blit()
- [GL] fixed copy and download of texture array slices
- [SgFSharp] removed unnecessary SRTP usage
- [SgFSharp] added Sg.lines'
- [Vulkan] implemented dynamic sampler states

### 5.1.5
- fixed Silk.NET.Core depenedency
- fixed renderToColorCube 

### 5.1.4
- updated packages

### 5.1.3
- [Vulkan] CommandTask no longer disposes ResourceManager
- [Sg] Added instancing utilities for IndexedGeometry 

### 5.1.2
- fixed thread abort exn on linux

### 5.1.1
- https://hackmd.io/58CqcVmnRoGq-X5gIrNThg

### 5.0.17
 - [GL] OpenVR support for GL
 
### 5.0.15
 - [GL] replaced EXT_direct_state_access with ARB_direct_state_access
 - [GL] fixed crashes when using core profile
 - [GL] RenderTask.Dispose no longer needs a transaction (https://github.com/aardvark-platform/aardvark.rendering/issues/60)

### 5.0.14
 - [GL] More robust parsing of GL and GLSL versions

### 5.0.3
 - [Text] fixed compatibility with render passes

### 5.0.0
 - [Base] updated aardvark to v5
 - [Base] reworked Buffer API: added BufferUsage flags
 - [Base] added indirect draw stride
 - [Base] refactored RenderObject drawcalls
 - [Base] removed IResizeBuffer, IMappedBuffer, IMappedIndirectBuffer
 - [Sg] reworked ManagedPool

### 4.12.4
 - [GL] fixed mip level calculation in texture upload

### 4.12.3
 - [Base] updated base packages

### 4.12.2
 - [Base] fixed GLVM loading for all plattforms

### 4.12.1
 - [Base] updated GLVM for linux

### 4.12.0
 - [GL] removed warnings from LodRenderer
 - [GL] added support for NormalUV texture (2-channel float images)

### 4.11.15
 - [GL] fixed BufferRuntime.Clear

### 4.11.12
 - [GL] added quad-buffered stereo support to GameWindow

### 4.11.8
 - [Base] fixed RenderTask.custom
 - [GL] fixed size 0 UniformBuffer alloc

### 4.11.7
 - [Base] updated packages / fixed memory leak

### 4.11.5
 - [Base] reverted memory leak fix

### 4.11.4
 - [Base] rmeoved hooking mechanism of dynamic uniforms (no need anymore, allowed overwrite of view/proj trafo)
 - [Base] moved Caches (UnaryCache, BinaryCache) to Base.FSharp
 - [Sg] fixed memory leak when using derived attirbutes (e.g. ModelViewTrafo, ModelViewProjTrafo)
 - [GL] fixed texture array uniforms 

### 4.11.3
 - LoD Render: removed debug ouput

### 4.11.2
 - [GL] fixed buffer resource stats
 - [GL] fixed unmanaged memory leak of VAO
 
