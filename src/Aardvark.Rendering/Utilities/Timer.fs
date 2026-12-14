namespace System.Threading

open System
open System.Runtime.InteropServices
open System.Security
open Aardvark.Base

module MultimediaTimer =

    module private Windows =
        type MultimediaTimerCallbackDel  = delegate of uint32 * uint32 * nativeint * uint32 * uint32 -> unit

        [<DllImport("winmm.dll", SetLastError = true); SuppressUnmanagedCodeSecurity>]
        extern uint32 timeSetEvent(uint32 msDelay, uint32 msResolution, nativeint callback, uint32& userCtx, uint32 eventType)

        [<DllImport("winmm.dll", SetLastError = true); SuppressUnmanagedCodeSecurity>]
        extern void timeKillEvent(uint32 timer)

        let start (interval : int) (callback : unit -> unit) =
            let del = MultimediaTimerCallbackDel(fun _ _ _ _ _ -> callback())
            let ptr = Marshal.PinDelegate del
            let mutable user = 0u
            let id = timeSetEvent(uint32 interval, 1u, ptr.Pointer, &user, 1u)
            if id = 0u then
                let err = Marshal.GetLastWin32Error()
                ptr.Dispose()
                failwithf "[Timer] could not start timer: %A" err
            else
                { new IDisposable with
                    member x.Dispose() =
                        timeKillEvent(id)
                        ptr.Dispose()
                }

    module private Linux =

        let start (interval : int) (callback : unit -> unit) =
            let waitMilliseconds =
                if interval < 0 then
                    // Retain legacy unsigned timeouts, rounded to milliseconds,
                    // rather than throwing from the timer's background thread.
                    int (uint32 (int64 interval * 1000L) / 1000u)
                else
                    interval
            let running = ref true
            let run () =
                while Volatile.Read running do
                    Thread.Sleep waitMilliseconds
                    callback()
            let thread = new Thread(ThreadStart(run), IsBackground = true)
            thread.Start()

            { new IDisposable with
                member x.Dispose() = 
                    running.Value <- false
            }

    type Trigger(ms : int) =
        let ticksPerMillisecond = int64 TimeSpan.TicksPerMillisecond
        let pulse = obj()

        let callback() =
            lock pulse (fun () ->
                Monitor.PulseAll pulse
            )

        let timer =
            match Environment.OSVersion  with
                | Windows -> Windows.start ms callback
                | _ -> Linux.start ms callback

        member x.Wait() =
            lock pulse (fun () ->
                Monitor.Wait pulse |> ignore
            )

        member x.Signal() =
            lock pulse (fun () ->
                Monitor.PulseAll pulse
            )

        member x.Dispose() =
            timer.Dispose()

        interface IDisposable with
            member x.Dispose() = x.Dispose()
