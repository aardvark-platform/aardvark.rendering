namespace Aardvark.Rendering.Tests.Rendering

open System
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Expecto

module ColorAttachmentSlots =

    module private Cases =

        type private Signature(slots : int list) =
            let colors =
                slots
                |> List.map (fun slot -> slot, { Name = Sym.ofString $"Output{slot}"; Format = TextureFormat.Rgba8 })
                |> Map.ofList

            member val Reads = 0 with get, set

            interface IFramebufferSignature with
                member _.Runtime = failwith "Unexpected runtime access"
                member _.Samples = 1
                member _.LayerCount = 1
                member _.PerLayerUniforms = Set.empty
                member _.DepthStencilAttachment = None
                member x.ColorAttachments =
                    x.Reads <- x.Reads + 1
                    colors
                member _.Dispose() = ()

        let private examples =
            [
                [],         0
                [0],        1
                [5],        6
                [0 .. 7],   8
                [6; 1; 3],  7
                [0 .. 63], 64
            ]

        let slotCount() =
            for slots, expected in examples do
                use signature = new Signature(slots)
                let count = (signature :> IFramebufferSignature).ColorAttachmentSlots
                Expect.equal count expected $"slots={slots}: highest slot plus one, or zero when empty"
                Expect.equal signature.Reads 1 $"slots={slots}: read the attachment map once"

        let allocation() =
            let iterations = 4096
            for slots, expected in examples do
                use signature = new Signature(slots) :> IFramebufferSignature
                for _ in 1 .. 100 do signature.ColorAttachmentSlots |> ignore
                let mutable total = 0
                let before = GC.GetAllocatedBytesForCurrentThread()
                for _ in 1 .. iterations do total <- total + signature.ColorAttachmentSlots
                let bytes = GC.GetAllocatedBytesForCurrentThread() - before
                Expect.equal total (iterations * expected) $"slots={slots}: repeated reads"
                // Allow a fixed-size key/value pair, but not a copy of every attachment.
                Expect.isLessThanOrEqual bytes (64L * int64 iterations) $"slots={slots}: allocation for {iterations} reads"

    let tests (target : TestTarget) =
        [
            "Highest slot determines the count",            Cases.slotCount
            "Allocation stays bounded as attachments grow", Cases.allocation
        ]
        |> prepareCasesCpu "Color attachment slots" target
