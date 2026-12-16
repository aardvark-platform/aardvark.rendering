namespace Aardvark.Rendering.Tests.Utilities

open System
open System.Diagnostics
open System.Runtime.ExceptionServices
open System.Runtime.InteropServices
open System.Threading
open System.Threading.Tasks
open Aardvark.Rendering
open Aardvark.Rendering.Tests
open Expecto

module Timer =

    module private Cases =

        let private timeout = TimeSpan.FromSeconds 1.0

        /// Runs the action on another thread and fails if it does not finish within the given time, so a
        /// regression that blocks forever fails the test instead of hanging the test run.
        let private within (limit : TimeSpan) (what : string) (action : unit -> unit) =
            let task = Task.Run(Action action)

            try
                if not (task.Wait limit) then
                    failtestf "%s did not finish within %.1f s" what limit.TotalSeconds
            with :? AggregateException as e when e.InnerExceptions.Count = 1 ->
                ExceptionDispatchInfo.Capture(e.InnerException).Throw()

        /// Starts waiter threads and returns once all of them are blocked in Wait(), so a single wakeup has
        /// to reach every one of them.
        let private startWaiters (count : int) (trigger : MultimediaTimer.Trigger) =
            let threads =
                Array.init count (fun _ ->
                    Thread(ThreadStart(fun () -> trigger.Wait()), IsBackground = true)
                )

            for t in threads do t.Start()

            let sw = Stopwatch.StartNew()
            let blocked (t : Thread) = t.ThreadState.HasFlag System.Threading.ThreadState.WaitSleepJoin

            while not (threads |> Array.forall blocked) do
                if sw.Elapsed > timeout then failtest "The waiters did not block in Wait()"
                Thread.Sleep 1

            // Blocked threads can only be in Monitor.Wait, the lock is never held for long; give the
            // last one a moment to settle anyway.
            Thread.Sleep 20
            threads

        let private expectAllReturn (what : string) (threads : Thread[]) =
            for t in threads do
                Expect.isTrue (t.Join timeout) $"{what} did not wake every waiter"

        // The median interval between ticks is robust against single stalls of the test thread, but catches a
        // timer with a coarser granularity, such as the default Windows timer resolution of about 15.6 ms.
        // macOS delays timed waits to coalesce wakeups, and .NET threads cannot opt out (their QoS class cannot
        // be raised), so ticks there are coarser (about 13 to 18 ms on GitHub runners). The bound only catches
        // a timer that is far too slow.
        let private maxMedianInterval =
            if RuntimeInformation.IsOSPlatform OSPlatform.OSX then 25.0 else 5.5

        let ticks() =
            within (TimeSpan.FromSeconds 10.0) "100 ticks of 5 ms" (fun () ->
                use trigger = new MultimediaTimer.Trigger(5)
                trigger.Wait() // align with the schedule

                let sw = Stopwatch.StartNew()
                let times =
                    Array.init 100 (fun _ ->
                        trigger.Wait()
                        sw.Elapsed.TotalMilliseconds
                    )

                let intervals = Array.append [| times.[0] |] (Array.pairwise times |> Array.map (fun (a, b) -> b - a))
                let median = (Array.sort intervals).[intervals.Length / 2]

                Expect.isGreaterThanOrEqual median 4.5 $"Median tick interval too short ({median:F2} ms)"
                Expect.isLessThanOrEqual median maxMedianInterval $"Median tick interval too long ({median:F2} ms)"
            )

        let invalidInterval() =
            for ms in [ 0; -1 ] do
                Expect.throwsT<ArgumentOutOfRangeException> (fun () -> new MultimediaTimer.Trigger(ms) |> ignore)
                    $"Expected an interval of {ms} ms to be rejected"

        let signalWakesWaiters() =
            within (TimeSpan.FromSeconds 5.0) "Signal" (fun () ->
                use trigger = new MultimediaTimer.Trigger(60000)
                let waiters = trigger |> startWaiters 4
                trigger.Signal()
                waiters |> expectAllReturn "Signal"
            )

        let disposeWakesWaiters() =
            within (TimeSpan.FromSeconds 5.0) "Dispose" (fun () ->
                let trigger = new MultimediaTimer.Trigger(60000)
                let waiters = trigger |> startWaiters 4

                // Stopping must interrupt the 60 s wait of the worker, not wait for its next tick.
                let sw = Stopwatch.StartNew()
                trigger.Dispose()
                Expect.isLessThan sw.Elapsed timeout "Dispose did not stop the timer promptly"

                waiters |> expectAllReturn "Dispose"

                // Once disposed, Wait returns immediately.
                trigger.Wait()
            )

        let repeatedDispose() =
            within (TimeSpan.FromSeconds 5.0) "Repeated Dispose" (fun () ->
                let trigger = new MultimediaTimer.Trigger(5)
                Parallel.For(0, 8, fun _ -> trigger.Dispose()) |> ignore
                trigger.Dispose()

                // A disposed trigger stays usable without throwing or blocking.
                trigger.Signal()
                trigger.Wait()
            )

    let tests (target : TestTarget) =
        [
            "Ticks at the interval",            Cases.ticks
            "Rejects non-positive intervals",   Cases.invalidInterval
            "Signal wakes all waiters",         Cases.signalWakesWaiters
            "Dispose wakes all waiters",        Cases.disposeWakesWaiters
            "Repeated and concurrent Dispose",  Cases.repeatedDispose
        ]
        |> prepareCasesCpu "Timer" target
