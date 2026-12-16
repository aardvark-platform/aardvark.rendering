namespace Aardvark.Rendering

open System
open System.Diagnostics
open System.Runtime.InteropServices
open System.Security
open System.Threading
open Microsoft.Win32.SafeHandles

module MultimediaTimer =

    /// Starts a dedicated worker thread running the given loop and returns a disposable that sets the given
    /// stop action, joins the thread and runs the given cleanup. Disposing on the worker itself would join
    /// its own thread, so it is rejected; the worker only wakes waiters and never runs user code.
    let private startWorker (loop : unit -> unit) (stop : unit -> unit) (cleanup : unit -> unit) =
        // No ThreadPriority: the Windows loop raises its own priority to time-critical, and on Linux and macOS
        // .NET thread priorities have little effect (on macOS they also opt the thread out of QoS classes).
        let thread = Thread(ThreadStart(loop), IsBackground = true, Name = "MultimediaTimer")
        thread.Start()

        { new IDisposable with
            member _.Dispose() =
                if Thread.CurrentThread = thread then
                    raise <| InvalidOperationException("[MultimediaTimer] cannot stop the timer from its own worker thread")

                stop()
                thread.Join()
                cleanup()
        }

    module private Windows =

        [<Literal>]
        let private CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2u

        [<Literal>]
        let private TIMER_ALL_ACCESS = 0x1F0003u

        [<DllImport("kernel32.dll", SetLastError = true); SuppressUnmanagedCodeSecurity>]
        extern SafeWaitHandle CreateWaitableTimerExW(nativeint lpTimerAttributes, nativeint lpTimerName, uint32 dwFlags, uint32 dwDesiredAccess)

        [<DllImport("kernel32.dll", SetLastError = true); SuppressUnmanagedCodeSecurity>]
        extern bool SetWaitableTimer(SafeWaitHandle hTimer, int64& lpDueTime, int lPeriod, nativeint pfnCompletionRoutine, nativeint lpArgToCompletionRoutine, bool fResume)

        [<Literal>]
        let private THREAD_PRIORITY_TIME_CRITICAL = 15

        [<DllImport("kernel32.dll"); SuppressUnmanagedCodeSecurity>]
        extern nativeint GetCurrentThread()

        [<DllImport("kernel32.dll"); SuppressUnmanagedCodeSecurity>]
        extern bool SetThreadPriority(nativeint hThread, int nPriority)

        [<DllImport("winmm.dll"); SuppressUnmanagedCodeSecurity>]
        extern uint32 timeBeginPeriod(uint32 uPeriod)

        [<DllImport("winmm.dll"); SuppressUnmanagedCodeSecurity>]
        extern uint32 timeEndPeriod(uint32 uPeriod)

        type private TimerWaitHandle(handle : SafeWaitHandle) as this =
            inherit WaitHandle()
            do this.SafeWaitHandle <- handle

        /// Creates a waitable timer. High-resolution timers (Windows 10 1803 and later) are accurate to about
        /// a millisecond without changing the system timer resolution. Older systems get a regular timer and
        /// the system timer resolution is raised to 1 ms instead; returns whether that was done.
        let private createTimer() =
            let timer = CreateWaitableTimerExW(0n, 0n, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS)

            if not timer.IsInvalid then
                timer, false
            else
                timer.Dispose()
                let timer = CreateWaitableTimerExW(0n, 0n, 0u, TIMER_ALL_ACCESS)

                if timer.IsInvalid then
                    let error = Marshal.GetLastWin32Error()
                    timer.Dispose()
                    failwithf "[MultimediaTimer] could not create timer (error %d)" error

                timeBeginPeriod 1u |> ignore
                timer, true

        let start (interval : int) (tick : unit -> unit) =
            let timer, raisedResolution = createTimer()

            // Relative due time in 100 ns units, then periodic with the interval in milliseconds.
            let mutable due = -10000L * int64 interval
            if not (SetWaitableTimer(timer, &due, interval, 0n, 0n, false)) then
                let error = Marshal.GetLastWin32Error()
                timer.Dispose()
                if raisedResolution then timeEndPeriod 1u |> ignore
                failwithf "[MultimediaTimer] could not start timer (error %d)" error

            let timerHandle = new TimerWaitHandle(timer)
            let stop = new ManualResetEvent(false)
            // WaitAny reports the first signaled handle, so the stop event comes first: a timer that is
            // signaled again whenever the worker returns must not hide a stop request.
            let handles = [| stop :> WaitHandle; timerHandle :> WaitHandle |]

            let loop() =
                // Time-critical like the system thread that ran multimedia timer callbacks; .NET's
                // ThreadPriority stops at Highest. The worker only wakes waiters, so this costs nothing.
                SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_TIME_CRITICAL) |> ignore

                while WaitHandle.WaitAny handles = 1 do
                    tick()

            let cleanup() =
                timerHandle.Dispose()
                stop.Dispose()
                if raisedResolution then timeEndPeriod 1u |> ignore

            startWorker loop (fun () -> stop.Set() |> ignore) cleanup

    module private Other =

        let start (interval : int) (tick : unit -> unit) =
            let stop = new ManualResetEventSlim(false)

            // Waits until the next tick on a fixed schedule, like a periodic timer, so wakeup delays and
            // the time spent in tick do not accumulate. Ticks missed while the thread was delayed collapse
            // into one. The wait has millisecond granularity, so it is rounded up to the scheduled time.
            let loop() =
                let clock = Stopwatch.StartNew()
                let period = float interval
                let mutable next = period
                let mutable running = true

                while running do
                    let remaining = next - clock.Elapsed.TotalMilliseconds
                    let timeout = if remaining > 0.0 then int (ceil remaining) else 0

                    if stop.Wait timeout then
                        running <- false
                    else
                        tick()
                        let now = clock.Elapsed.TotalMilliseconds
                        next <- next + period * max 1.0 (floor ((now - next) / period) + 1.0)

            startWorker loop stop.Set stop.Dispose

    /// Wakes threads waiting in Wait() every given number of milliseconds.
    type Trigger(ms : int) =
        do if ms <= 0 then raise <| ArgumentOutOfRangeException(nameof ms, ms, "The interval must be positive.")

        let pulse = obj()
        let mutable disposed = false

        let tick() =
            lock pulse (fun () ->
                Monitor.PulseAll pulse
            )

        let timer =
            if RuntimeInformation.IsOSPlatform OSPlatform.Windows then Windows.start ms tick
            else Other.start ms tick

        /// Blocks until the next tick, a call to Signal() or disposal. Returns immediately once disposed.
        member x.Wait() =
            lock pulse (fun () ->
                if not disposed then
                    Monitor.Wait pulse |> ignore
            )

        /// Wakes all threads waiting in Wait().
        member x.Signal() =
            tick()

        /// Stops the timer and wakes all threads waiting in Wait().
        member x.Dispose() =
            let first =
                lock pulse (fun () ->
                    let first = not disposed
                    disposed <- true
                    Monitor.PulseAll pulse
                    first
                )

            if first then
                timer.Dispose()

        interface IDisposable with
            member x.Dispose() = x.Dispose()
