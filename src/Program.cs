using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SimBlip
{
    internal static class Program
    {
        public const string Version = "1.0";

        [STAThread]
        static int Main(string[] args)
        {
            string diag = ArgValue(args, "--diag");
            string selftest = ArgValue(args, "--selftest");
            string vjoycheck = ArgValue(args, "--vjoycheck");
            if (vjoycheck != null)
                return Diag.VJoyCheck(vjoycheck);
            if (diag != null || selftest != null)
                return Diag.Run(selftest ?? diag, selftest != null);

            bool created;
            using (Mutex m = new Mutex(true, "Local\\SimBlip.SingleInstance.v1", out created))
            {
                if (!created)
                {
                    MessageBox.Show("SimBlip ya está abierto (mira en la bandeja del sistema, junto al reloj).", "SimBlip",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                Tune();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    Log.Write("Interfaz: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Log.Write("Error fatal: " + e.ExceptionObject);
                    Engine cur = Engine.Current;
                    if (cur != null) cur.Emergency();
                };
                int page = 0;
                string ps = ArgValue(args, "--page");
                if (ps != null) int.TryParse(ps, out page);
                Application.Run(new MainForm(page));
                GC.KeepAlive(m);
            }
            return 0;
        }

        static string ArgValue(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : "";
            }
            return null;
        }

        /// <summary>Ajustes de proceso para responder al milisegundo incluso con el juego en primer plano.</summary>
        public static void Tune()
        {
            try { Native.SetProcessDPIAware(); } catch { }
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; } catch { }
            try
            {
                // Que Windows 11 no "ahorre energía" con nuestro proceso cuando la ventana está tapada por el juego:
                // EXECUTION_SPEED (sin EcoQoS) + IGNORE_TIMER_RESOLUTION (respetar temporizadores precisos).
                Native.PROCESS_POWER_THROTTLING_STATE st = new Native.PROCESS_POWER_THROTTLING_STATE();
                st.Version = 1;
                st.ControlMask = 0x1 | 0x4;
                st.StateMask = 0;
                uint size = (uint)Marshal.SizeOf(typeof(Native.PROCESS_POWER_THROTTLING_STATE));
                if (!Native.SetProcessInformation(Native.GetCurrentProcess(), 4, ref st, size))
                {
                    st.ControlMask = 0x1;
                    Native.SetProcessInformation(Native.GetCurrentProcess(), 4, ref st, size);
                }
            }
            catch { }
            try { GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; } catch { }
        }
    }

    /// <summary>Modo diagnóstico por línea de comandos: --diag [archivo] o --selftest [archivo].</summary>
    internal static class Diag
    {
        /// <summary>
        /// Prueba de extremo a extremo: SimBlip escribe en vJoy y se lee el dispositivo vJoy tal como lo ve Windows
        /// (y por tanto el juego). Sólo mueve ejes; no pulsa botones.
        /// </summary>
        public static int VJoyCheck(string outPath)
        {
            if (string.IsNullOrEmpty(outPath)) outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "prueba_vjoy.txt");
            Program.Tune();
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            Engine e = new Engine();
            Settings st = new Settings();
            st.Mode = 3;
            st.ForwardShifts = false;
            st.BlipLevel = 60;
            st.BlipDurationMs = 300;
            st.ClutchUpLevel = 100;
            st.ClutchUpMs = 300;
            e.Start(st);
            Thread.Sleep(2000);
            sb.AppendLine("SimBlip " + Program.Version + " - prueba de salida vJoy - " + DateTime.Now);
            sb.AppendLine("vJoy: " + e.VJoyStatus);
            HidDevice vd = null;
            foreach (HidDevice d in e.Devices) if (d.IsVJoy) vd = d;
            if (vd == null || !e.VJoyReady)
            {
                sb.AppendLine("RESULTADO: FALLO - no se ve el dispositivo vJoy o no está conectado.");
            }
            else
            {
                int ix = vd.IndexOfAxis("01:30:0"), iy = vd.IndexOfAxis("01:31:0");
                Func<string> read = delegate
                {
                    return string.Format(ci, "eje X (gas) = {0,5:0.0} %   eje Y (embrague) = {1,5:0.0} %",
                        ix >= 0 ? vd.AxisValues[ix] * 100 : -1, iy >= 0 ? vd.AxisValues[iy] * 100 : -1);
                };
                sb.AppendLine("En reposo:                     " + read());
                double restX = ix >= 0 ? vd.AxisValues[ix] : -1;
                e.InjectShift(false);
                Thread.Sleep(120);
                double blipX = ix >= 0 ? vd.AxisValues[ix] : -1;
                sb.AppendLine("120 ms tras LEVA BAJAR:        " + read());
                Thread.Sleep(500);
                e.InjectShift(true);
                Thread.Sleep(120);
                double cluY = iy >= 0 ? vd.AxisValues[iy] : -1;
                sb.AppendLine("120 ms tras LEVA SUBIR:        " + read());
                Thread.Sleep(500);
                double endX = ix >= 0 ? vd.AxisValues[ix] : -1, endY = iy >= 0 ? vd.AxisValues[iy] : -1;
                sb.AppendLine("Al terminar:                   " + read());
                bool ok = Math.Abs(restX) < 0.02 && Math.Abs(blipX - 0.60) < 0.02 && Math.Abs(cluY - 1.0) < 0.02 && endX < 0.02 && endY < 0.02;
                sb.AppendLine(ok ? "RESULTADO: OK - Windows recibe el golpe de gas (60 %) y el embrague (100 %) por vJoy."
                                 : "RESULTADO: FALLO - los valores leídos no coinciden con los esperados.");
            }
            e.Stop();
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }

        public static int Run(string outPath, bool selftest)
        {
            if (string.IsNullOrEmpty(outPath))
                outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, selftest ? "autotest.txt" : "diagnostico.txt");
            Program.Tune();
            CultureInfo ci = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder();
            Engine e = new Engine();
            Settings st = new Settings();
            if (selftest)
            {
                st.Mode = 3;
                st.CutOnUpshift = true;
                st.ForwardShifts = true;
                e.TraceEnabled = true;
            }
            e.Start(st);
            Thread.Sleep(2500);

            sb.AppendLine("SimBlip " + Program.Version + " - " + (selftest ? "autotest" : "diagnóstico") + " - " + DateTime.Now);
            sb.AppendLine("Motor en marcha: " + e.Running);
            sb.AppendLine("Temporizador de alta resolución: " + (e.HighResTimer ? "sí" : "no"));
            sb.AppendLine("vJoy: " + e.VJoyStatus);
            sb.AppendLine("Error de entrada: " + (e.InputError ?? "ninguno"));
            sb.AppendLine(string.Format(ci, "Retraso medio del temporizador: {0:0.0} us (máx {1:0.0} us)", e.TimerLateUs, e.TimerLateMaxUs));
            sb.AppendLine();
            foreach (HidDevice d in e.Devices)
            {
                sb.AppendLine(string.Format("Dispositivo: {0}{1}", d.Name, d.IsVJoy ? "  [vJoy]" : ""));
                sb.AppendLine(string.Format("  Clave: {0}   VID:PID = {1:X4}:{2:X4}   Informes/s: {3}", d.Key, d.Vid, d.Pid, d.ReportRate));
                sb.AppendLine(string.Format("  Ejes: {0}   Botones: {1}", d.Axes.Length, d.ButtonCount));
                for (int i = 0; i < d.Axes.Length; i++)
                {
                    AxisInfo a = d.Axes[i];
                    sb.AppendLine(string.Format(ci, "    {0,-12} [{1}] bits={2} rango={3}..{4}{5}  valor={6:0.000}",
                        a.Name, a.Key, a.Bits, a.Min, a.Max, a.Signed ? " (con signo)" : "", d.AxisValues[i]));
                }
                StringBuilder pressed = new StringBuilder();
                for (int u = 1; u < d.Buttons.Length; u++) if (d.Buttons[u]) pressed.Append(u).Append(' ');
                sb.AppendLine("  Botones pulsados ahora: " + (pressed.Length > 0 ? pressed.ToString() : "ninguno"));
                sb.AppendLine();
            }

            if (selftest)
            {
                e.InjectShift(false);
                Thread.Sleep(400);
                e.InjectShift(true);
                Thread.Sleep(400);
                e.InjectShift(false);
                Thread.Sleep(60);
                e.InjectShift(false);
                Thread.Sleep(400);
                sb.AppendLine(string.Format(ci, "Reacción (pulsación → salida calculada): última {0:0.0} us, media {1:0.0} us, máx {2:0.0} us",
                    e.LastReactionUs, e.AvgReactionUs, e.MaxReactionUs));
                sb.AppendLine(string.Format(ci, "Retraso medio del temporizador: {0:0.0} us (máx {1:0.0} us)", e.TimerLateUs, e.TimerLateMaxUs));
                sb.AppendLine("Ajustes: golpe 60 % / 110 ms + bajada 10 ms; embrague subir 100 % / 70 ms; corte 50 ms; cambios reenviados (subir +10 ms, bajar +0 ms, pulsación 50 ms)");

                // Modo asignación: las levas deben barrer los ejes sin hacer cambios ni golpes de gas.
                e.TraceEnabled = false;
                Thread.Sleep(200);
                int upBefore = e.UpCount, downBefore = e.DownCount;
                e.AssignUntilTick = Environment.TickCount + 60000;
                sb.AppendLine();
                sb.AppendLine("=== MODO ASIGNACIÓN ===");
                foreach (bool up in new bool[] { true, false })
                {
                    e.InjectShift(up);
                    StringBuilder series = new StringBuilder();
                    for (int k = 0; k < 54; k++)
                    {
                        Thread.Sleep(100);
                        series.Append((int)Math.Round((up ? e.OutThr : e.OutClu) * 100)).Append(' ');
                    }
                    sb.AppendLine((up ? "Leva SUBIR → gas vJoy" : "Leva BAJAR → embrague vJoy") + " cada 100 ms (%): " + series.ToString().Trim());
                }
                sb.AppendLine(string.Format("Cambios contados durante el modo asignación: subir {0}, bajar {1} (deben ser 0)", e.UpCount - upBefore, e.DownCount - downBefore));
                e.AssignUntilTick = 0;
            }
            e.Stop();
            if (selftest) sb.Append(e.DumpTrace());
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
            return 0;
        }
    }
}
