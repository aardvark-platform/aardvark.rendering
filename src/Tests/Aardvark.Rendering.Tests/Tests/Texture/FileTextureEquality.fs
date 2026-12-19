namespace Aardvark.Rendering.Tests.Texture

open System
open System.Collections.Generic
open System.IO
open Aardvark.Base
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Expecto

module FileTextureEquality =

    module private Cases =

        type private Loader =
            { Id : int }
            interface IPixLoader with
                member x.Name = string x.Id
                member _.CanEncode = false
                member _.CanDecode = true
                member _.LoadFromFile _ = failtest "Unexpected file load"
                member _.LoadFromStream _ = failtest "Unexpected stream load"
                member _.SaveToFile(_, _, _) = failtest "Unexpected file save"
                member _.SaveToStream(_, _, _) = failtest "Unexpected stream save"
                member _.GetInfoFromFile _ = failtest "Unexpected file inspection"
                member _.GetInfoFromStream _ = failtest "Unexpected stream inspection"

        let private path = "unopened/texture.png"
        let private loader id = { Id = id } :> IPixLoader

        let private check (context : string) expected (a : StreamTexture) (b : StreamTexture) =
            for direction, left, right in ["forward", a, b; "reverse", b, a] do
                let label = $"{context}, {direction}"
                Expect.equal (left.Equals(box right)) expected (label + ": object equality")
                Expect.equal ((left :> IEquatable<StreamTexture>).Equals right) expected (label + ": stream equality")
                Expect.equal (EqualityComparer<StreamTexture>.Default.Equals(left, right)) expected (label + ": default comparer")
                if expected then Expect.equal (left.GetHashCode()) (right.GetHashCode()) (label + ": hash")

        let fileValues() =
            for bits in 0 .. 7 do
                let flags = enum<TextureParams> bits
                for useLoader in [false; true] do
                    let create() =
                        let preferred = if useLoader then loader 1 else null
                        FileTexture(String(path.ToCharArray()), flags, preferred)
                    let a, b = create(), create()
                    let context = $"flags={flags}, useLoader={useLoader}"
                    Expect.isTrue ((a :> IEquatable<FileTexture>).Equals b) (context + ": file equality")
                    check context true a b
                    Expect.isFalse ((a :> IEquatable<StreamTexture>).Equals Unchecked.defaultof<_>) (context + ": null")

        let collections() =
            let files = Dictionary<StreamTexture, int>()
            let unique = HashSet<StreamTexture>()
            let variants =
                [ "default",     FileTexture(path)
                  "path",        FileTexture("unopened/Texture.png")
                  "no mipmaps",  FileTexture(path, false)
                  "compression", FileTexture(path, TextureParams.Compress)
                  "sRGB",        FileTexture(path, TextureParams.PreferSrgb)
                  "loader one",  FileTexture(path, true, loader 1)
                  "loader two",  FileTexture(path, true, loader 2) ]
            for index, (context, key) in List.indexed variants do
                let equivalent = FileTexture(key.Path, key.TextureParams, key.PreferredLoader)
                for name, previous in List.take index variants do check $"{context} vs {name}" false previous key
                files.Add(key, index)
                Expect.isTrue (unique.Add key) (context + ": distinct key")
                let found, value = files.TryGetValue equivalent
                let added = unique.Add equivalent
                Expect.equal (found, value, added) (true, index, false) (context + ": lookup, value and duplicate insertion")
            Expect.equal unique.Count variants.Length "One key per file value"

        let plainStreams() =
            let factory name = Func<unit, Stream>(fun () -> failtest $"Unexpected open: {name}")
            let openStream = factory "first"
            let plain = StreamTexture(openStream)
            check "shared factory" true plain (StreamTexture(openStream))
            check "other factory" false plain (StreamTexture(factory "second"))
            check "different flags" false plain (StreamTexture(openStream, false))
            check "different loader" false plain (StreamTexture(openStream, true, loader 1))
            check "file and plain stream" false plain (FileTexture(path))

    let tests (target : TestTarget) =
        [
            "File values through stream references", Cases.fileValues
            "Stream dictionary and set keys",        Cases.collections
            "Plain streams and mixed types",         Cases.plainStreams
        ]
        |> prepareCasesCpu "File texture equality" target
