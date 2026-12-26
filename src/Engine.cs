using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SimBlip
{
    /// <summary>
    /// Motor en tiempo real. Vive en su propio hilo con prioridad crítica:
    ///  - Recibe los informes HID por Raw Input en cuanto llegan (sin sondeo).
    ///  - Al detectar la pulsación de una leva aplica golpe de gas / embrague en el mismo instante.
    ///  - Los finales de cada acción se programan con un temporizador de alta resolución (&lt;0,5 ms).
    ///  - El acelerador y el embrague físicos se reenvían continuamente a vJoy.
    /// </summary>
    internal sealed class Engine : IButtonSink
    {
        sealed class MsgWindow : NativeWindow
        {
            public MsgWindow()
            {
                CreateParams cp = new CreateParams();
                cp.Caption = "SimBlip.Engine";
                cp.Parent = new IntPtr(-3); // HWND_MESSAGE: ventana invisible sólo para mensajes
                CreateHandle(cp);
            }
        }

        /// <summary>Pulsación programada de un botón vJoy (para los cambios reenviados).</summary>
        sealed class Pulse
        {
            public bool On;
            public long OnAt = long.MaxValue;
            public long OffAt = long.MaxValue;
            public int Queued;

            public void Request(long at)
            {
                if (!On && OnAt == long.MaxValue) OnAt = at;
                else if (Queued < 4) Queued++;
            }

            public void Update(long now, long pulse, long gap)
            {
                if (!On && now >= OnAt)
                {
                    On = true;
                    OnAt = long.MaxValue;
                    OffAt = now + pulse;
                }
                else if (On && now >= OffAt)
                {
                    On = false;
                    OffAt = long.MaxValue;
                    if (Queued > 0) { Queued--; OnAt = now + gap; }
                }
            }

            public void Reset()
            {
                On = false; OnAt = long.MaxValue; OffAt = long.MaxValue; Queued = 0;
            }
        }

        public static readonly long Freq = Stopwatch.Frequency;
        public static long Ms(double ms) { return (long)(ms * Freq / 1000.0); }
        public const int TestLengthMs = 1600;
        public const int TestSweeps = 3;
        public const int TestDelayMs = 5000;
        public static Engine Current;

        // ---------- Estado publicado (lo lee la interfaz) ----------
        public volatile HidDevice[] Devices = new HidDevice[0];
        public volatile string VJoyStatus = "Iniciando…";
        public volatile bool VJoyReady;
        public volatile string InputError;
        public volatile bool ToggledOn = true;
        public volatile int UpCount, DownCount;
        public volatile int LastBtnSeq, LastBtnUsage;
        public volatile HidDevice LastBtnDev;
        public volatile float PedThr, PedClu, OutThr, OutClu;
        public volatile bool PaddleUp, PaddleDown;
        public volatile int UpFlash, DownFlash;
        public volatile float LastReactionUs = -1, AvgReactionUs = -1, MaxReactionUs = -1;
        public volatile float TimerLateUs = -1, TimerLateMaxUs = -1;
        public volatile bool HighResTimer;
        public volatile int TestState;
        public volatile int TestStartTick;
        /// <summary>Modo asignación: hasta este Environment.TickCount las levas mueven los ejes de vJoy en vez de cambiar. 0 = apagado.</summary>
        public volatile int AssignUntilTick;
        public bool AssignActive
        {
            get { int t = AssignUntilTick; return t != 0 && t - Environment.TickCount > 0; }
        }
        public volatile bool Running;

        // ---------- Traza (autotest) ----------
        public bool TraceEnabled;
        const int TraceMax = 16384;
        readonly long[] trT = new long[TraceMax];
        readonly float[] trThr = new float[TraceMax], trClu = new float[TraceMax];
        readonly byte[] trBtn = new byte[TraceMax];
        int trN;
        float trLastThr = -1, trLastClu = -1;
        int trLastBtn = -1;
        readonly List<long> trMarks = new List<long>();
        readonly List<string> trLabels = new List<string>();

        // ---------- Interno (sólo hilo del motor) ----------
        Thread thread;
        volatile bool stop;
        readonly AutoResetEvent cmdEvent = new AutoResetEvent(false);
        readonly ConcurrentQueue<Action> cmds = new ConcurrentQueue<Action>();
        readonly object pendingLock = new object();
        volatile Settings pending;
        Settings s = new Settings();
        readonly List<HidDevice> devs = new List<HidDevice>();
        readonly HashSet<long> rejected = new HashSet<long>();
        readonly VJoyOut vj = new VJoyOut();
        MsgWindow win;
        IntPtr timer = IntPtr.Zero;
        IntPtr[] waitHandles;
        IntPtr rawBuf = IntPtr.Zero;
        int rawBufSize, headerSize;
        HidDevice upDev, downDev, toggleDev, thrDev, cluDev, lastHit;
        int thrAx = -1, cluAx = -1;
        long lastUpT, lastDownT, lastToggleT;
        long blipStart, blipEnd, blipRampEnd;
        double blipLevel;
        long cluStart, cluEnd;
        double cluLevel;
        long cutStart, cutEnd;
        readonly Pulse pulseUp = new Pulse(), pulseDown = new Pulse();
        int testKind;
        long testStart;
        long msgTime, reactionStart;
        bool reactionPending;
        long lastHouse, nextVJoyTry, deadline;
        double lateSum, lateMax;
        int lateN, errorCount;
        int vjId = -1, vjThrAx = -1, vjCluAx = -1;
        bool vjInit, nextPrecise;
        const double SpinWindowMs = 1.0;

        public Engine()
        {
            int t = Environment.TickCount - 100000;
            UpFlash = t;
            DownFlash = t;
            long farPast = -Ms(100000);
            lastUpT = farPast; lastDownT = farPast; lastToggleT = farPast;
        }

        // ================= API para la interfaz =================

        public void Start(Settings initial)
        {
            Current = this;
            lock (pendingLock) pending = initial.Clone();
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "SimBlip motor";
            thread.Priority = ThreadPriority.Highest;
            thread.Start();
        }

        public void Stop()
        {
            stop = true;
            cmdEvent.Set();
            if (thread != null) thread.Join(3000);
        }

        public void Apply(Settings st)
        {
            lock (pendingLock) pending = st.Clone();
            cmdEvent.Set();
        }

        public void Post(Action a)
        {
            cmds.Enqueue(a);
            cmdEvent.Set();
        }

        public void StartTest(int kind, int delayMs)
        {
            TestStartTick = Environment.TickCount + delayMs;
            TestState = kind;
            Post(delegate
            {
                testKind = kind;
                testStart = Stopwatch.GetTimestamp() + Ms(delayMs);
                TestState = kind;
            });
        }

        public void RetryVJoy()
        {
            Post(delegate { vj.Close(); OpenVJoy(); nextVJoyTry = Stopwatch.GetTimestamp() + Ms(3000); });
        }

        /// <summary>Simula una pulsación de leva (para el autotest).</summary>
        public void InjectShift(bool up)
        {
            Post(delegate
            {
                long t = Stopwatch.GetTimestamp();
                msgTime = t;
                trMarks.Add(t);
                trLabels.Add((up ? "LEVA SUBIR" : "LEVA BAJAR") + (AssignActive ? " (modo asignación)" : ""));
                Paddle(up, t);
            });
        }

        /// <summary>Último recurso si el programa se cae: gas y embrague a cero.</summary>
        public void Emergency()
        {
            try { vj.Close(); } catch { }
        }

        // ================= Hilo del motor =================

        void Run()
        {
            try
            {
                Native.SetThreadPriority(Native.GetCurrentThread(), Native.THREAD_PRIORITY_TIME_CRITICAL);
                Native.timeBeginPeriod(1);
                timer = Native.CreateWaitableTimerExW(IntPtr.Zero, null, Native.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Native.TIMER_ALL_ACCESS);
                HighResTimer = timer != IntPtr.Zero;
                if (timer == IntPtr.Zero) timer = Native.CreateWaitableTimerExW(IntPtr.Zero, null, 0, Native.TIMER_ALL_ACCESS);
                if (timer == IntPtr.Zero) throw new InvalidOperationException("No se pudo crear el temporizador");
                waitHandles = new IntPtr[] { timer, cmdEvent.SafeWaitHandle.DangerousGetHandle() };

                headerSize = 8 + 2 * IntPtr.Size;
                rawBufSize = 16384;
                rawBuf = Marshal.AllocHGlobal(rawBufSize);

                win = new MsgWindow();
                ushort[] usages = { 4, 5, 8 }; // joystick, gamepad, controlador multi-eje
                Native.RAWINPUTDEVICE[] rid = new Native.RAWINPUTDEVICE[usages.Length];
                for (int i = 0; i < usages.Length; i++)
                {
                    rid[i].UsagePage = 1;
                    rid[i].Usage = usages[i];
                    rid[i].Flags = Native.RIDEV_INPUTSINK | Native.RIDEV_DEVNOTIFY; // también con el juego en primer plano
                    rid[i].Target = win.Handle;
                }
                if (!Native.RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))))
                    InputError = "No se pudo registrar la lectura de dispositivos (error " + Marshal.GetLastWin32Error() + ").";

                // Compilar ya todo el código del camino crítico: la primera pulsación será tan rápida como las demás.
                PreJit(typeof(Engine));
                PreJit(typeof(Pulse));
                PreJit(typeof(HidDevice));
                PreJit(typeof(VJoyOut));

                EnumerateDevices();
                TakeSettings();
                OpenVJoy();
                vjInit = true;
                long now = Stopwatch.GetTimestamp();
                nextVJoyTry = now + Ms(3000);
                lastHouse = now;
                Running = true;

                while (!stop)
                {
                    try
                    {
                        Iterate();
                    }
                    catch (Exception ex)
                    {
                        errorCount++;
                        if (errorCount <= 20) Log.Write("Motor: " + ex);
                        Thread.Sleep(1);
                    }
                }
            }
            catch (Exception ex)
            {
                InputError = "Error del motor: " + ex.Message;
                Log.Write("Motor (fatal): " + ex);
            }
            finally
            {
                Running = false;
                try { vj.Close(); } catch { }
                VJoyReady = false;
                VJoyStatus = "Motor detenido";
                try { if (win != null) win.DestroyHandle(); } catch { }
                if (timer != IntPtr.Zero) Native.CloseHandle(timer);
                Native.timeEndPeriod(1);
                foreach (HidDevice d in devs) d.Free();
                if (rawBuf != IntPtr.Zero) Marshal.FreeHGlobal(rawBuf);
                rawBuf = IntPtr.Zero;
            }
        }

        static void PreJit(Type t)
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (System.Reflection.MethodInfo mi in t.GetMethods(all))
            {
                if (mi.IsAbstract || mi.ContainsGenericParameters || (mi.Attributes & System.Reflection.MethodAttributes.PinvokeImpl) != 0) continue;
                try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(mi.MethodHandle); } catch { }
            }
        }

        void Iterate()
        {
            // 1) Entradas: se procesan todas las que haya en cola.
            Native.MSG m;
            while (Native.PeekMessage(out m, IntPtr.Zero, 0, 0, Native.PM_REMOVE))
            {
                if (m.message == Native.WM_INPUT)
                {
                    msgTime = Stopwatch.GetTimestamp();
                    OnRawInput(m.lParam);
                }
                else if (m.message == Native.WM_INPUT_DEVICE_CHANGE)
                {
                    OnDeviceChange((int)m.wParam.ToInt64(), m.lParam);
                }
                Native.DispatchMessage(ref m);
            }

            // 2) Órdenes de la interfaz y ajustes nuevos.
            Action a;
            while (cmds.TryDequeue(out a)) a();
            if (pending != null) TakeSettings();

            // 3) Calcular y enviar salidas.
            long now = Stopwatch.GetTimestamp();
            if (deadline != 0 && now >= deadline)
            {
                double late = (now - deadline) * 1e6 / Freq;
                lateSum += late;
                lateN++;
                if (late > lateMax) lateMax = late;
                deadline = 0;
            }
            Step(now);
            if (now - lastHouse >= Ms(250)) Housekeeping(now);
            if (stop) return;

            // 4) Dormir hasta el próximo evento programado o hasta que llegue una entrada.
            //    Para eventos de una acción (fin del golpe, del embrague, del cambio…) el último
            //    milisegundo se espera de forma activa: precisión de microsegundos. Esa espera se
            //    interrumpe al instante si llega cualquier entrada nueva, así que nunca retrasa una leva.
            long next = NextDeadline(now);
            now = Stopwatch.GetTimestamp();
            long dt = next - now;
            deadline = nextPrecise ? next : 0;
            if (nextPrecise && dt <= Ms(SpinWindowMs))
            {
                while (Stopwatch.GetTimestamp() < next)
                {
                    if ((Native.GetQueueStatus(Native.QS_INPUTISH) >> 16) != 0 || !cmds.IsEmpty || pending != null || stop) return;
                    Thread.SpinWait(10);
                }
                return;
            }
            long wakeIn = nextPrecise ? dt - Ms(SpinWindowMs) : dt;
            if (wakeIn < Ms(0.05)) wakeIn = Ms(0.05);
            long due = -(long)(wakeIn * 10000000.0 / Freq);
            if (due >= 0) due = -1;
            Native.SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
            Native.MsgWaitForMultipleObjectsEx(2, waitHandles, Native.INFINITE, Native.QS_ALLINPUT, Native.MWMO_INPUTAVAILABLE);
        }

        void OnRawInput(IntPtr hRaw)
        {
            uint size = (uint)rawBufSize;
            uint r = Native.GetRawInputData(hRaw, Native.RID_INPUT, rawBuf, ref size, (uint)headerSize);
            if (r == uint.MaxValue)
            {
                uint need = 0;
                Native.GetRawInputData(hRaw, Native.RID_INPUT, IntPtr.Zero, ref need, (uint)headerSize);
                if (need <= rawBufSize || need > (1u << 22)) return;
                Marshal.FreeHGlobal(rawBuf);
                rawBufSize = (int)need + 1024;
                rawBuf = Marshal.AllocHGlobal(rawBufSize);
                size = (uint)rawBufSize;
                r = Native.GetRawInputData(hRaw, Native.RID_INPUT, rawBuf, ref size, (uint)headerSize);
                if (r == uint.MaxValue) return;
            }
            if (Marshal.ReadInt32(rawBuf, 0) != (int)Native.RIM_TYPEHID) return;
            IntPtr hDev = Marshal.ReadIntPtr(rawBuf, 8);
            HidDevice d = FindByHandle(hDev);
            if (d == null)
            {
                d = AddDevice(hDev);
                if (d == null) return;
            }
            int sizeHid = Marshal.ReadInt32(rawBuf, headerSize);
            int count = Marshal.ReadInt32(rawBuf, headerSize + 4);
            if (sizeHid <= 0 || count <= 0 || headerSize + 8 + (long)sizeHid * count > r) return;
            IntPtr data = rawBuf + (headerSize + 8);
            for (int i = 0; i < count; i++)
                d.Parse(data + i * sizeHid, (uint)sizeHid, this, msgTime);
        }

        void OnDeviceChange(int code, IntPtr h)
        {
            if (code == Native.GIDC_ARRIVAL)
            {
                if (FindByHandle(h) == null)
                {
                    rejected.Remove(h.ToInt64());
                    AddDevice(h);
                }
            }
            else if (code == Native.GIDC_REMOVAL)
            {
                HidDevice d = FindByHandle(h);
                if (d != null)
                {
                    d.Connected = false;
                    d.ReleaseAll(this, Stopwatch.GetTimestamp());
                    devs.Remove(d);
                    if (lastHit == d) lastHit = null;
                    d.Free();
                    Publish();
                    Resolve();
                    Log.Write("Desconectado: " + d.Name);
                }
                rejected.Remove(h.ToInt64());
            }
        }

        void EnumerateDevices()
        {
            uint count = 0;
            uint sz = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICELIST));
            if (Native.GetRawInputDeviceList(null, ref count, sz) == uint.MaxValue || count == 0) return;
            Native.RAWINPUTDEVICELIST[] list = new Native.RAWINPUTDEVICELIST[count + 8];
            count = (uint)list.Length;
            uint got = Native.GetRawInputDeviceList(list, ref count, sz);
            if (got == uint.MaxValue) return;
            for (int i = 0; i < got; i++)
                if (list[i].dwType == Native.RIM_TYPEHID && FindByHandle(list[i].hDevice) == null)
                    AddDevice(list[i].hDevice);
        }

        HidDevice FindByHandle(IntPtr h)
        {
            if (lastHit != null && lastHit.Handle == h) return lastHit;
            for (int i = 0; i < devs.Count; i++)
            {
                if (devs[i].Handle == h)
                {
                    lastHit = devs[i];
                    return lastHit;
                }
            }
            return null;
        }

        HidDevice AddDevice(IntPtr h)
        {
            long key = h.ToInt64();
            if (rejected.Contains(key)) return null;
            HidDevice d = HidDevice.TryCreate(h);
            if (d == null)
            {
                rejected.Add(key);
                return null;
            }
            string baseKey = d.Key;
            int n = 2;
            while (KeyInUse(d.Key)) { d.Key = baseKey + "#" + n; n++; }
            devs.Add(d);
            Publish();
            Resolve();
            Log.Write(string.Format("Dispositivo: {0} [{1}] {2} ejes, {3} botones", d.Name, d.Key, d.Axes.Length, d.ButtonCount));
            return d;
        }

        bool KeyInUse(string key)
        {
            for (int i = 0; i < devs.Count; i++) if (devs[i].Key == key) return true;
            return false;
        }

        void Publish()
        {
            Devices = devs.ToArray();
        }

        HidDevice FindByKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < devs.Count; i++)
            {
                HidDevice d = devs[i];
                if (d.Connected && !d.IsVJoy && d.Key == key) return d;
            }
            return null;
        }

        void Resolve()
        {
            Settings st = s;
            upDev = st.UpBtn > 0 ? FindByKey(st.UpDev) : null;
            downDev = st.DownBtn > 0 ? FindByKey(st.DownDev) : null;
            toggleDev = st.ToggleBtn > 0 ? FindByKey(st.ToggleDev) : null;
            thrDev = FindByKey(st.ThrDev);
            thrAx = thrDev != null ? thrDev.IndexOfAxis(st.ThrAxis) : -1;
            if (thrAx < 0) thrDev = null;
            cluDev = FindByKey(st.CluDev);
            cluAx = cluDev != null ? cluDev.IndexOfAxis(st.CluAxis) : -1;
            if (cluAx < 0) cluDev = null;
            PaddleUp = upDev != null && st.UpBtn < upDev.Buttons.Length && upDev.Buttons[st.UpBtn];
            PaddleDown = downDev != null && st.DownBtn < downDev.Buttons.Length && downDev.Buttons[st.DownBtn];
        }

        void TakeSettings()
        {
            Settings ns;
            lock (pendingLock)
            {
                ns = pending;
                pending = null;
            }
            if (ns == null) return;
            if (ns.VJoyBtnUp != s.VJoyBtnUp || ns.VJoyBtnDown != s.VJoyBtnDown || ns.ForwardShifts != s.ForwardShifts)
            {
                vj.ReleaseButtons();
                pulseUp.Reset();
                pulseDown.Reset();
            }
            bool reopen = ns.VJoyId != vjId || ns.VJoyThrottleAxis != vjThrAx || ns.VJoyClutchAxis != vjCluAx;
            s = ns;
            Resolve();
            if (reopen && vjInit)
            {
                vj.Close();
                OpenVJoy();
                nextVJoyTry = Stopwatch.GetTimestamp() + Ms(3000);
            }
        }

        void OpenVJoy()
        {
            vjId = s.VJoyId;
            vjThrAx = s.VJoyThrottleAxis;
            vjCluAx = s.VJoyClutchAxis;
            vj.Open(vjId, vjThrAx, vjCluAx);
            VJoyReady = vj.Ready;
            VJoyStatus = vj.Status;
        }

        void Housekeeping(long now)
        {
            double secs = (now - lastHouse) / (double)Freq;
            lastHouse = now;
            if (secs <= 0) secs = 0.25;
            for (int i = 0; i < devs.Count; i++)
            {
                HidDevice d = devs[i];
                long r = d.Reports;
                d.ReportRate = (int)Math.Round((r - d.ReportsPrev) / secs);
                d.ReportsPrev = r;
            }
            if (!vj.Ready && now >= nextVJoyTry)
            {
                OpenVJoy();
                nextVJoyTry = now + Ms(3000);
            }
            VJoyReady = vj.Ready;
            VJoyStatus = vj.Status;
            if (lateN > 0)
            {
                TimerLateUs = (float)(lateSum / lateN);
                TimerLateMaxUs = (float)lateMax;
                lateSum = 0; lateMax = 0; lateN = 0;
            }
        }

        // ================= Lógica de cambios =================

        public void OnButton(HidDevice dev, int usage, bool down, long t)
        {
            if (dev.IsVJoy) return;
            if (down)
            {
                LastBtnDev = dev;
                LastBtnUsage = usage;
                LastBtnSeq = LastBtnSeq + 1;
            }
            Settings st = s;
            if (dev == upDev && usage == st.UpBtn)
            {
                PaddleUp = down;
                if (down) Paddle(true, t);
            }
            else if (dev == downDev && usage == st.DownBtn)
            {
                PaddleDown = down;
                if (down) Paddle(false, t);
            }
            if (down && dev == toggleDev && usage == st.ToggleBtn && t - lastToggleT > Ms(300))
            {
                lastToggleT = t;
                bool on = !ToggledOn;
                ToggledOn = on;
                if (st.Beep) Beep(on ? 1400 : 600, on ? 90 : 170);
            }
        }

        /// <summary>Pulsación de una leva (real o simulada).</summary>
        void Paddle(bool up, long t)
        {
            if (AssignActive)
            {
                // Modo asignación: la leva de subir barre el acelerador de vJoy y la de bajar el embrague,
                // sin golpe de gas ni embrague automático, para que el asistente de calibración del juego
                // detecte el eje de vJoy y no el del pedal físico.
                if (up) UpFlash = Environment.TickCount; else DownFlash = Environment.TickCount;
                testKind = up ? 1 : 2;
                testStart = t + Ms(250);
                TestStartTick = Environment.TickCount + 250;
                TestState = testKind;
                Beep(up ? 1200 : 800, 70);
                return;
            }
            Shift(up, t);
        }

        static void Beep(int freq, int ms)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Console.Beep(freq, ms); } catch { }
            });
        }

        void Shift(bool up, long t)
        {
            Settings st = s;
            long deb = Ms(st.DebounceMs);
            if (up)
            {
                if (t - lastUpT < deb) return;
                lastUpT = t;
                UpCount = UpCount + 1;
                UpFlash = Environment.TickCount;
            }
            else
            {
                if (t - lastDownT < deb) return;
                lastDownT = t;
                DownCount = DownCount + 1;
                DownFlash = Environment.TickCount;
            }

            bool assist = ToggledOn;
            bool fwd = st.ForwardShifts;
            if (up)
            {
                bool doClutch = assist && (st.Mode == 2 || st.Mode == 3) && st.ClutchUpLevel > 0;
                bool doCut = assist && st.CutOnUpshift;
                blipStart = 0; blipEnd = 0; blipRampEnd = 0; // subir cancela cualquier golpe de gas en curso
                long shiftAt = t + (fwd && (doClutch || doCut) ? Ms(st.ShiftUpDelayMs) : 0);
                if (doClutch)
                {
                    cluStart = t;
                    cluEnd = t + Ms(st.ClutchUpMs);
                    cluLevel = st.ClutchUpLevel / 100.0;
                    if (fwd && cluEnd < shiftAt + Ms(20)) cluEnd = shiftAt + Ms(20);
                }
                if (doCut)
                {
                    cutStart = t;
                    cutEnd = t + Ms(st.CutMs);
                    if (fwd && cutEnd < shiftAt + Ms(20)) cutEnd = shiftAt + Ms(20);
                }
                if (fwd) pulseUp.Request(shiftAt);
            }
            else
            {
                bool doBlip = assist && (st.Mode == 1 || st.Mode == 3) && st.BlipLevel > 0;
                bool doClutch = assist && st.ClutchOnDownshift && st.ClutchDownLevel > 0;
                cutStart = 0; cutEnd = 0; // reducir cancela un corte de gas en curso
                long shiftAt = t + (fwd && (doBlip || doClutch) ? Ms(st.ShiftDownDelayMs) : 0);
                if (doBlip)
                {
                    blipStart = t + Ms(st.BlipDelayMs);
                    blipEnd = blipStart + Ms(st.BlipDurationMs);
                    if (fwd && blipEnd < shiftAt + Ms(10)) blipEnd = shiftAt + Ms(10);
                    blipRampEnd = blipEnd + Ms(st.BlipRampMs);
                    blipLevel = st.BlipLevel / 100.0;
                }
                if (doClutch)
                {
                    cluStart = t;
                    cluEnd = t + Ms(st.ClutchDownMs);
                    cluLevel = st.ClutchDownLevel / 100.0;
                    if (fwd && cluEnd < shiftAt + Ms(20)) cluEnd = shiftAt + Ms(20);
                }
                if (fwd) pulseDown.Request(shiftAt);
            }
            reactionPending = true;
            reactionStart = msgTime;
        }

        static double ReadPedal(HidDevice d, int ax, double rest, double full, int dzPct)
        {
            if (d == null || ax < 0 || !d.Connected) return 0;
            double[] vals = d.AxisValues;
            if (ax >= vals.Length) return 0;
            double den = full - rest;
            if (den > -0.02 && den < 0.02) return 0;
            double v = (vals[ax] - rest) / den;
            double dz = dzPct / 100.0;
            if (dz > 0) v = (v - dz) / (1 - 2 * dz);
            if (v < 0) v = 0; else if (v > 1) v = 1;
            return v;
        }

        void Step(long now)
        {
            Settings st = s;
            double pThr = ReadPedal(thrDev, thrAx, st.ThrRest, st.ThrFull, st.DeadzonePct);
            double pClu = ReadPedal(cluDev, cluAx, st.CluRest, st.CluFull, st.DeadzonePct);
            double thr = pThr, clu = pClu;

            if (now >= cutStart && now < cutEnd) thr = 0;
            if (now >= blipStart && now < blipRampEnd)
            {
                double b = blipLevel;
                if (now >= blipEnd)
                {
                    long rl = blipRampEnd - blipEnd;
                    b = rl > 0 ? blipLevel * (1.0 - (double)(now - blipEnd) / rl) : 0;
                }
                if (b > thr) thr = b; // si pisas más que el golpe, manda tu pie
            }
            if (now >= cluStart && now < cluEnd && cluLevel > clu) clu = cluLevel;

            bool testUp = false, testDown = false;
            if (testKind != 0 && now >= testStart)
            {
                // Ejes: 3 barridos 0→100→0 seguidos (para que el asistente de calibración del juego no se lo pierda).
                // Botones: una pulsación de 0,4 s.
                double cyc = (now - testStart) / (double)Ms(TestLengthMs);
                int cycles = testKind <= 2 ? TestSweeps : 1;
                if (cyc >= cycles)
                {
                    testKind = 0;
                    TestState = 0;
                }
                else
                {
                    double ph = cyc - Math.Floor(cyc);
                    double tri = ph < 0.5 ? ph * 2 : (1 - ph) * 2;
                    if (testKind == 1) thr = tri;
                    else if (testKind == 2) clu = tri;
                    else if (testKind == 3) testUp = cyc < 0.25;
                    else if (testKind == 4) testDown = cyc < 0.25;
                }
            }

            pulseUp.Update(now, Ms(st.ShiftPulseMs), Ms(15));
            pulseDown.Update(now, Ms(st.ShiftPulseMs), Ms(15));

            vj.SetAxes(thr, clu);
            vj.SetButton(st.VJoyBtnUp, pulseUp.On || testUp);
            vj.SetButton(st.VJoyBtnDown, pulseDown.On || testDown);

            PedThr = (float)pThr;
            PedClu = (float)pClu;
            OutThr = (float)thr;
            OutClu = (float)clu;

            if (reactionPending)
            {
                reactionPending = false;
                double us = (Stopwatch.GetTimestamp() - reactionStart) * 1e6 / Freq;
                LastReactionUs = (float)us;
                AvgReactionUs = AvgReactionUs < 0 ? (float)us : (float)(AvgReactionUs * 0.8 + us * 0.2);
                if (us > MaxReactionUs) MaxReactionUs = (float)us;
            }

            if (TraceEnabled) TraceRecord(now, thr, clu, pulseUp.On, pulseDown.On);
        }

        long NextDeadline(long now)
        {
            long idle = now + Ms(50);
            long next = idle;
            Consider(ref next, now, blipStart);
            Consider(ref next, now, blipEnd);
            Consider(ref next, now, blipRampEnd);
            if (now >= blipEnd && now < blipRampEnd)
            {
                long stepT = now + Ms(0.5); // bajada suave en pasos de 0,5 ms
                if (stepT < next) next = stepT;
            }
            Consider(ref next, now, cluStart);
            Consider(ref next, now, cluEnd);
            Consider(ref next, now, cutStart);
            Consider(ref next, now, cutEnd);
            Consider(ref next, now, pulseUp.OnAt);
            Consider(ref next, now, pulseUp.OffAt);
            Consider(ref next, now, pulseDown.OnAt);
            Consider(ref next, now, pulseDown.OffAt);
            if (testKind != 0)
            {
                if (now < testStart) Consider(ref next, now, testStart);
                else
                {
                    long stepT = now + Ms(4);
                    if (stepT < next) next = stepT;
                }
            }
            nextPrecise = next != idle;
            return next;
        }

        static void Consider(ref long next, long now, long t)
        {
            if (t > now && t < next) next = t;
        }

        // ================= Traza para el autotest =================

        void TraceRecord(long now, double thr, double clu, bool bu, bool bd)
        {
            int b = (bu ? 1 : 0) | (bd ? 2 : 0);
            float ft = (float)thr, fc = (float)clu;
            if (ft == trLastThr && fc == trLastClu && b == trLastBtn) return;
            if (trN >= TraceMax) return;
            trT[trN] = now; trThr[trN] = ft; trClu[trN] = fc; trBtn[trN] = (byte)b; trN++;
            trLastThr = ft; trLastClu = fc; trLastBtn = b;
        }

        public string DumpTrace()
        {
            StringBuilder sb = new StringBuilder();
            CultureInfo ci = CultureInfo.InvariantCulture;
            int mark = -1;
            for (int i = 0; i < trN; i++)
            {
                while (mark + 1 < trMarks.Count && trMarks[mark + 1] <= trT[i])
                {
                    mark++;
                    sb.AppendLine();
                    sb.AppendLine("=== " + trLabels[mark] + " (t = 0) ===");
                }
                if (mark < 0) continue;
                double ms = (trT[i] - trMarks[mark]) * 1000.0 / Freq;
                sb.AppendLine(string.Format(ci, "  t = {0,8:0.000} ms   gas = {1,5:0.0} %   embrague = {2,5:0.0} %   vJoy subir = {3}   vJoy bajar = {4}",
                    ms, trThr[i] * 100, trClu[i] * 100, (trBtn[i] & 1) != 0 ? 1 : 0, (trBtn[i] & 2) != 0 ? 1 : 0));
            }
            return sb.ToString();
        }
    }
}
