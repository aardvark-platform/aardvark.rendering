namespace Aardvark.Rendering

open FSharp.Data.Adaptive

[<RequireQualifiedAccess>]
type DrawCalls =
    | Direct   of aval<DrawCallInfo[]>
    | Indirect of aval<IndirectBuffer>