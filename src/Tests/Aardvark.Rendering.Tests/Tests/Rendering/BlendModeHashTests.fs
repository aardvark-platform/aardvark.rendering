namespace Aardvark.Rendering.Tests.Rendering

open System
open System.Collections.Generic
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Expecto

module BlendModeHash =

    module private Cases =

        let private mode enabled sc sa dc da co ao =
            { Enabled = enabled
              SourceColorFactor = enum<BlendFactor> sc
              SourceAlphaFactor = enum<BlendFactor> sa
              DestinationColorFactor = enum<BlendFactor> dc
              DestinationAlphaFactor = enum<BlendFactor> da
              ColorOperation = enum<BlendOperation> co
              AlphaOperation = enum<BlendOperation> ao }

        let private copy (x : BlendMode) =
            mode x.Enabled (int x.SourceColorFactor) (int x.SourceAlphaFactor) (int x.DestinationColorFactor)
                (int x.DestinationAlphaFactor) (int x.ColorOperation) (int x.AlphaOperation)

        let private grid =
            [| for sc in 0 .. 18 do
                for dc in 0 .. 18 do
                    for co in 0 .. 4 do
                        for ao in 0 .. 4 do
                            yield mode true sc ((sc * 7 + dc) % 19) dc ((dc * 11 + sc) % 19) co ao |]

        let private arbitrary count =
            let mutable state = 917u
            let next() = state <- 1664525u * state + 1013904223u; int state
            Array.init count (fun _ -> mode true (next()) (next()) (next()) (next()) (next()) (next()))

        let private boundaries =
            [| for field in 0 .. 5 do
                for value in [Int32.MinValue; -65536; -1; 0; 1; 65536; Int32.MaxValue] do
                    let values = [|2; 3; 4; 5; 1; 2|]
                    values.[field] <- value
                    yield mode true values.[0] values.[1] values.[2] values.[3] values.[4] values.[5] |]

        let private enabled = Array.concat [ [|BlendMode.Blend; BlendMode.Add; BlendMode.Multiply|]; grid; boundaries; arbitrary 257 ]
        let private disabled = Array.map (fun x -> { x with Enabled = false }) (Array.append boundaries (arbitrary 257))
        let private comparer = EqualityComparer<BlendMode>.Default

        let enabledContracts() =
            for i in 0 .. enabled.Length - 1 do
                let value = enabled.[i]
                let other = copy value
                let context = $"enabled fixture={i}, value={value}"
                Expect.isTrue (value.Equals other) (context + ": equal field values")
                let expected = value.GetHashCode()
                Expect.equal (other.GetHashCode()) expected (context + ": equal values have equal hashes")
                Expect.equal (comparer.GetHashCode other) expected (context + ": default comparer agrees with direct hashing")
                let boxed = box other
                Expect.equal (boxed.GetHashCode()) expected (context + ": preboxed dispatch agrees with direct hashing")
                Expect.equal (value.GetHashCode()) expected (context + ": repeated hash is stable within the process")

        let disabledContracts() =
            for i in 0 .. disabled.Length - 1 do
                let value = disabled.[i]
                let context = $"disabled fixture={i}, ignored fields={value}"
                Expect.isTrue (value.Equals BlendMode.None) (context + ": disabled configuration remains ignored")
                Expect.equal (value.GetHashCode(), comparer.GetHashCode value) (0, 0) (context + ": disabled hashes remain zero")
                Expect.isFalse (value.Equals { value with Enabled = true }) (context + ": enabled and disabled remain unequal")
            Expect.equal (Unchecked.defaultof<BlendMode>.GetHashCode()) 0 "default struct remains disabled with a zero hash"

        let private key (x : BlendMode) =
            if x.Enabled then
                struct (true, int x.SourceColorFactor, int x.SourceAlphaFactor, int x.DestinationColorFactor, int x.DestinationAlphaFactor, int x.ColorOperation, int x.AlphaOperation)
            else struct (false, 0, 0, 0, 0, 0, 0)

        let collections() =
            let values = Array.concat [enabled.[0 .. 256]; boundaries; arbitrary 257; disabled]
            let dictionary = Dictionary<BlendMode, int>()
            let set = HashSet<BlendMode>()
            let reference = Dictionary<struct (bool * int * int * int * int * int * int), int>()
            let referenceSet = HashSet<struct (bool * int * int * int * int * int * int)>()
            for i in 0 .. values.Length - 1 do
                dictionary.[values.[i]] <- i
                reference.[key values.[i]] <- i
                Expect.equal (set.Add values.[i]) (referenceSet.Add (key values.[i])) $"fixture={i}: set insertion and duplicate classification"
            Expect.equal dictionary.Count reference.Count "dictionary key count"
            Expect.equal set.Count referenceSet.Count "set key count"
            for i in 0 .. values.Length - 1 do
                let value = copy values.[i]
                let context = $"fixture={i}, value={value}"
                Expect.equal dictionary.[value] reference.[key value] (context + ": equal copy retrieves the stored value")
                Expect.isTrue (set.Contains value) (context + ": set finds equal copies")
            let absent = mode true Int32.MaxValue Int32.MaxValue Int32.MaxValue Int32.MaxValue Int32.MaxValue Int32.MaxValue
            Expect.isFalse (dictionary.ContainsKey absent) "an absent enabled key is not found"
            Expect.isFalse (set.Contains absent) "set rejects an absent enabled key"
            for value in values do
                Expect.equal (dictionary.Remove value) (reference.Remove (key value)) $"value={value}: dictionary removal"
                Expect.equal (set.Remove value) (referenceSet.Remove (key value)) $"value={value}: set removal"
            Expect.equal (dictionary.Count, set.Count) (0, 0) "all logical keys removed"

        let distribution() =
            for name, values in ["valid enum grid", grid; "arbitrary enums", arbitrary 4096] do
                let counts = Dictionary<int, int>()
                let buckets = HashSet<int>()
                for value in values do
                    let hash = value.GetHashCode()
                    let exists, count = counts.TryGetValue hash
                    counts.[hash] <- if exists then count + 1 else 1
                    buckets.Add(hash &&& 1023) |> ignore
                Expect.isGreaterThanOrEqual counts.Count (values.Length * 95 / 100) $"corpus={name}, count={values.Length}: representative distinct hashes"
                Expect.isLessThanOrEqual (counts.Values |> Seq.max) 8 $"corpus={name}: no excessive collision chain"
                Expect.isGreaterThanOrEqual buckets.Count 900 $"corpus={name}: representative low-bit bucket spread"
            for field in 0 .. 5 do
                let hashes = HashSet<int>()
                for value in 0 .. (if field < 4 then 18 else 4) do
                    let fields = Array.zeroCreate<int> 6
                    fields.[field] <- value
                    hashes.Add((mode true fields.[0] fields.[1] fields.[2] fields.[3] fields.[4] fields.[5]).GetHashCode()) |> ignore
                Expect.isGreaterThan hashes.Count 1 $"field={field}: each enum field contributes to enabled hashing"

        let private allocationBytes useComparer (values : BlendMode[]) =
            let mutable checksum = 0
            for i in 0 .. 1023 do
                let value = values.[i % values.Length]
                checksum <- checksum ^^^ (if useComparer then comparer.GetHashCode value else value.GetHashCode())
            let before = GC.GetAllocatedBytesForCurrentThread()
            for i in 0 .. 4095 do
                let value = values.[i % values.Length]
                checksum <- checksum ^^^ (if useComparer then comparer.GetHashCode value else value.GetHashCode())
            let allocated = GC.GetAllocatedBytesForCurrentThread() - before
            GC.KeepAlive checksum
            allocated

        let allocation() =
            // Construct fixtures and obtain the comparer before measuring; no caller boxing is included.
            let enabled = Array.append [|BlendMode.Blend; BlendMode.Add; BlendMode.Multiply|] boundaries
            let disabled = Array.map (fun x -> { x with Enabled = false }) enabled
            let directEnabled = allocationBytes false enabled
            let comparerEnabled = allocationBytes true enabled
            let directDisabled = allocationBytes false disabled
            let comparerDisabled = allocationBytes true disabled
            Expect.equal (directEnabled, comparerEnabled, directDisabled, comparerDisabled) (0L, 0L, 0L, 0L)
                "4096 hashes per path: direct enabled, comparer enabled, direct disabled and comparer disabled must allocate zero bytes"

    let tests (target : TestTarget) =
        [
            "enabled and arbitrary enum contracts", Cases.enabledContracts
            "disabled configuration contracts",     Cases.disabledContracts
            "dictionary and set compatibility",     Cases.collections
            "representative hash distribution",     Cases.distribution
            "allocation-free direct and comparer",  Cases.allocation
        ]
        |> prepareCasesCpu "BlendMode hashing" target
