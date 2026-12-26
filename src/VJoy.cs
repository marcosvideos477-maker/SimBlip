using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SimBlip
{
    /// <summary>API del driver vJoy (vJoyInterface.dll, se carga desde la instalación de vJoy).</summary>
    internal static class VJoyApi
    {
        const string Dll = "vJoyInterface.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool vJoyEnabled();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int GetVJDStatus(uint id);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool AcquireVJD(uint id);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void RelinquishVJD(uint id);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool SetAxis(int value, uint id, uint axis);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool SetBtn(bool value, uint id, byte button);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisExist(uint id, uint axis);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisMax(uint id, uint axis, out int max);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern bool GetVJDAxisMin(uint id, uint axis, out int min);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int GetVJDButtonNumber(uint id);

        static bool loaded;
        public static string DllPath;

        public static bool EnsureLoaded()
        {
            if (loaded) return true;
            string p = FindDll();
            if (p == null) return false;
            IntPtr h = Native.LoadLibraryEx(p, IntPtr.Zero, 0x00000008); // LOAD_WITH_ALTERED_SEARCH_PATH
            if (h == IntPtr.Zero) return false;
            DllPath = p;
            loaded = true;
            return true;
        }

        static string FindDll()
        {
            string sub = Environment.Is64BitProcess ? "x64" : "x86";
            List<string> c = new List<string>();
            c.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vJoyInterface.dll"));
            foreach (RegistryView view in new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (RegistryKey hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey un = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (un == null) continue;
                        foreach (string name in un.GetSubKeyNames())
                        {
                            using (RegistryKey k = un.OpenSubKey(name))
                            {
                                if (k == null) continue;
                                string dn = k.GetValue("DisplayName") as string;
                                if (dn == null || dn.IndexOf("vJoy", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                string loc = (k.GetValue("InstallLocation") as string) ?? (k.GetValue("Inno Setup: App Path") as string);
                                if (string.IsNullOrEmpty(loc)) continue;
                                c.Add(Path.Combine(loc, sub, "vJoyInterface.dll"));
                                c.Add(Path.Combine(loc, "vJoyInterface.dll"));
                            }
                        }
                    }
                }
                catch { }
            }
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            c.Add(Path.Combine(pf, "vJoy", sub, "vJoyInterface.dll"));
            c.Add(@"C:\Program Files\vJoy\" + sub + @"\vJoyInterface.dll");
            foreach (string p in c)
            {
                try { if (File.Exists(p)) return p; } catch { }
            }
            return null;
        }

        public static string AxisName(uint axis)
        {
            switch (axis)
            {
                case 0x30: return "X";
                case 0x31: return "Y";
                case 0x32: return "Z";
                case 0x33: return "Rx";
                case 0x34: return "Ry";
                case 0x35: return "Rz";
                case 0x36: return "Slider 1";
                case 0x37: return "Slider 2";
            }
            return "?";
        }
    }

    /// <summary>Salida hacia el juego: acelerador, embrague y botones de cambio en un dispositivo vJoy.</summary>
    internal sealed class VJoyOut
    {
        public bool Ready;
        public string Status = "vJoy sin iniciar";
        uint id, thrAxis, cluAxis;
        bool hasClutch;
        int thrMin, thrMax, cluMin, cluMax, nButtons;
        int lastThr = int.MinValue, lastClu = int.MinValue;
        readonly bool[] lastBtn = new bool[129];

        public bool Open(int devId, int thrAx, int cluAx)
        {
            Close();
            id = (uint)devId;
            thrAxis = (uint)thrAx;
            cluAxis = (uint)cluAx;
            if (!VJoyApi.EnsureLoaded())
            {
                Status = "vJoy no está instalado. Instálalo desde la página «vJoy y juego».";
                return false;
            }
            try
            {
                if (!VJoyApi.vJoyEnabled())
                {
                    Status = "vJoy está instalado pero desactivado: abre «Configure vJoy» y marca «Enable vJoy».";
                    return false;
                }
                int st = VJoyApi.GetVJDStatus(id);
                if (st == 2) { Status = string.Format("El vJoy #{0} lo usa otro programa (Joystick Gremlin, FreePIE…). Ciérralo o elige otro número.", id); return false; }
                if (st == 3) { Status = string.Format("El dispositivo vJoy #{0} no existe: créalo en «Configure vJoy».", id); return false; }
                if (st != 0 && st != 1) { Status = string.Format("Estado desconocido del vJoy #{0}.", id); return false; }
                if (st == 1 && !VJoyApi.AcquireVJD(id)) { Status = string.Format("No se pudo tomar el vJoy #{0}.", id); return false; }
                if (!VJoyApi.GetVJDAxisExist(id, thrAxis))
                {
                    VJoyApi.RelinquishVJD(id);
                    Status = string.Format("El vJoy #{0} no tiene el eje {1} activado (actívalo en «Configure vJoy»).", id, VJoyApi.AxisName(thrAxis));
                    return false;
                }
                hasClutch = cluAxis != thrAxis && VJoyApi.GetVJDAxisExist(id, cluAxis);
                if (!VJoyApi.GetVJDAxisMin(id, thrAxis, out thrMin)) thrMin = 0;
                if (!VJoyApi.GetVJDAxisMax(id, thrAxis, out thrMax) || thrMax <= thrMin) { thrMin = 0; thrMax = 32767; }
                if (hasClutch)
                {
                    if (!VJoyApi.GetVJDAxisMin(id, cluAxis, out cluMin)) cluMin = 0;
                    if (!VJoyApi.GetVJDAxisMax(id, cluAxis, out cluMax) || cluMax <= cluMin) { cluMin = 0; cluMax = 32767; }
                }
                nButtons = VJoyApi.GetVJDButtonNumber(id);
                if (nButtons < 0) nButtons = 0;
                if (nButtons > 128) nButtons = 128;

                Ready = true;
                lastThr = int.MinValue;
                lastClu = int.MinValue;
                for (int b = 1; b <= nButtons; b++) { VJoyApi.SetBtn(false, id, (byte)b); lastBtn[b] = false; }
                SetAxes(0, 0);
                if (!Ready) return false;
                Status = string.Format("Conectado a vJoy #{0} · gas → eje {1} · embrague → {2} · {3} botones",
                    id, VJoyApi.AxisName(thrAxis), hasClutch ? "eje " + VJoyApi.AxisName(cluAxis) : "(sin eje)", nButtons);
                return true;
            }
            catch (DllNotFoundException) { Status = "No se pudo cargar vJoyInterface.dll. Reinstala vJoy."; }
            catch (EntryPointNotFoundException) { Status = "Tu versión de vJoy es muy antigua. Instala la 2.2 o superior."; }
            catch (BadImageFormatException) { Status = "vJoyInterface.dll no es de 64 bits. Reinstala vJoy."; }
            catch (Exception ex) { Status = "Error de vJoy: " + ex.Message; }
            Ready = false;
            return false;
        }

        public bool HasClutch { get { return hasClutch; } }

        public void SetAxes(double thr, double clu)
        {
            if (!Ready) return;
            int v = thrMin + (int)Math.Round(thr * (thrMax - thrMin));
            if (v != lastThr)
            {
                if (!VJoyApi.SetAxis(v, id, thrAxis)) { Lost(); return; }
                lastThr = v;
            }
            if (hasClutch)
            {
                int c = cluMin + (int)Math.Round(clu * (cluMax - cluMin));
                if (c != lastClu)
                {
                    if (!VJoyApi.SetAxis(c, id, cluAxis)) { Lost(); return; }
                    lastClu = c;
                }
            }
        }

        public void SetButton(int button, bool on)
        {
            if (!Ready || button < 1 || button > nButtons) return;
            if (lastBtn[button] == on) return;
            if (!VJoyApi.SetBtn(on, id, (byte)button)) { Lost(); return; }
            lastBtn[button] = on;
        }

        public void ReleaseButtons()
        {
            if (!Ready) return;
            for (int b = 1; b <= nButtons; b++)
                if (lastBtn[b]) SetButton(b, false);
        }

        void Lost()
        {
            Ready = false;
            Status = "Se perdió la conexión con vJoy. Reintentando…";
        }

        /// <summary>Deja gas y embrague a 0, suelta los botones y libera el dispositivo.</summary>
        public void Close()
        {
            if (!Ready) return;
            Ready = false;
            try
            {
                VJoyApi.SetAxis(thrMin, id, thrAxis);
                if (hasClutch) VJoyApi.SetAxis(cluMin, id, cluAxis);
                for (int b = 1; b <= nButtons; b++)
                    if (lastBtn[b]) { VJoyApi.SetBtn(false, id, (byte)b); lastBtn[b] = false; }
                VJoyApi.RelinquishVJD(id);
            }
            catch { }
            Status = "vJoy liberado";
        }
    }
}
