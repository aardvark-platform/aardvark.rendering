namespace Aardvark.Rendering.Tests.Utilities

open System
open System.Runtime.InteropServices
open System.Threading
open Aardvark.Rendering.Tests
open Expecto

module Timers =

    module private Cases =

        let private timeout = TimeSpan.FromSeconds 5.0

        let private withWaiter interval count action =
            use timer = new MultimediaTimer.Trigger(interval)
            use doneWaiting = new ManualResetEventSlim(false)
            let mutable stop = false
            let mutable wakes = 0
            let mutable error = None
            let run() =
                try
                    try
                        while not (Volatile.Read(&stop)) && Volatile.Read(&wakes) < count do
                            timer.Wait()
                            if not (Volatile.Read(&stop)) then Interlocked.Increment(&wakes) |> ignore
                    with e -> error <- Some e
                finally
                    doneWaiting.Set()
            let waiter = Thread(ThreadStart run, IsBackground = true)
            waiter.Start()
            try
                let ready() = doneWaiting.IsSet || (waiter.ThreadState &&& ThreadState.WaitSleepJoin) <> enum 0
                Expect.isTrue (SpinWait.SpinUntil(Func<bool>(ready), timeout)) $"interval={interval}: waiter reaches Wait"
                action timer (fun () -> Volatile.Read(&wakes)) doneWaiting
            finally
                Volatile.Write(&stop, true)
                // Pulse repeatedly to cover the race between the loop condition and Wait.
                let joined = SpinWait.SpinUntil(Func<bool>(fun () -> timer.Signal(); waiter.Join(1)), timeout)
                Expect.isTrue joined $"interval={interval}: owned waiter must terminate"
                match error with
                | Some error -> raise error
                | None -> ()

        let longIntervals() =
            let failures = ResizeArray<string>()
            // Multiples crossing the unsigned microsecond boundary used to become sub-millisecond waits.
            // MaxValue and -2 retain long-delay controls, including legacy negative-input compatibility.
            for interval in [4294968; 8589935; 12884902; 17179870; Int32.MaxValue; -2] do
                withWaiter interval 1 (fun _ wakes doneWaiting ->
                    if doneWaiting.Wait(TimeSpan.FromMilliseconds 250.0) then
                        failures.Add($"interval={interval}: long wait woke without Signal, count={wakes()}"))
            Expect.isEmpty failures (String.concat "\n" failures)

        let ordinaryIntervals() =
            for interval in [1; 5; 10; 20] do
                withWaiter interval 3 (fun _ wakes doneWaiting ->
                    Expect.isTrue (doneWaiting.Wait timeout) $"interval={interval}: periodic ticks eventually wake the waiter"
                    Expect.equal (wakes()) 3 $"interval={interval}: multiple periodic wakes")

        let explicitSignal() =
            for disposeFirst in [false; true] do
                withWaiter Int32.MaxValue 1 (fun timer wakes doneWaiting ->
                    if disposeFirst then timer.Dispose()
                    Expect.isFalse (doneWaiting.Wait(TimeSpan.FromMilliseconds 20.0)) $"disposed={disposeFirst}: no implicit waiter wake"
                    timer.Signal()
                    Expect.isTrue (doneWaiting.Wait timeout) $"disposed={disposeFirst}: explicit Signal wakes a long-interval waiter"
                    Expect.equal (wakes()) 1 $"disposed={disposeFirst}: exactly one explicit wake")

    let tests (target : TestTarget) =
        [
            if not (RuntimeInformation.IsOSPlatform OSPlatform.Windows) then
                "Long intervals do not wrap into rapid ticks", Cases.longIntervals
                "Ordinary intervals tick periodically",        Cases.ordinaryIntervals
                "Explicit Signal wakes long waiters",          Cases.explicitSignal
        ]
        |> prepareCasesCpu "Multimedia timer" target
