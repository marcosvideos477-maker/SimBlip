using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SimBlip
{
    internal interface IButtonSink
    {
        void OnButton(HidDevice dev, int usage, bool down, long t);
    }

    internal sealed class AxisInfo
    {
        public ushort Page, Usage, Link;
        public int Bits;
        public long Min, Max;
        public bool Signed;
        public string Key = "", Name = "";
    }

    /// <summary>
    /// Un volante, pedalera o mando leído directamente por Raw Input + HID.
    /// Se procesa cada informe en cuanto llega (sin sondeo), así que la latencia es la del propio USB.
    /// </summary>
    internal sealed class HidDevice
    {
        public IntPtr Handle;
        public string Path = "", Key = "", Name = "";
        public int Vid, Pid;
        public bool IsVJoy;
        public volatile bool Connected = true;
        public IntPtr Preparsed = IntPtr.Zero;
        public AxisInfo[] Axes = new AxisInfo[0];
        public double[] AxisValues = new double[0];   // 0..1 normalizado al rango lógico del eje
        public bool[] Buttons = new bool[0];          // índice = número de botón HID (1..N)
        public int ButtonCount;
        public long Reports, ReportsPrev;
        public volatile int ReportRate;
        bool[] scratch = new bool[0];
        ushort[] usageBuf;

        public int IndexOfAxis(string key)
        {
            if (string.IsNullOrEmpty(key)) return -1;
            for (int i = 0; i < Axes.Length; i++)
                if (Axes[i].Key == key) return i;
            return -1;
        }

        public void Free()
        {
            IntPtr p = Preparsed;
            Preparsed = IntPtr.Zero;
            if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }

        /// <summary>Decodifica un informe HID. Sin asignaciones de memoria (no provoca pausas del GC).</summary>
        public void Parse(IntPtr report, uint len, IButtonSink sink, long t)
        {
            IntPtr pre = Preparsed;
            if (pre == IntPtr.Zero) return;
            Reports++;

            AxisInfo[] axes = Axes;
            double[] vals = AxisValues;
            for (int i = 0; i < axes.Length; i++)
            {
                AxisInfo ax = axes[i];
                uint raw;
                if (Native.HidP_GetUsageValue(Native.HidP_Input, ax.Page, ax.Link, ax.Usage, out raw, pre, report, len) != Native.HIDP_STATUS_SUCCESS)
                    continue; // este eje no viaja en este informe: se conserva el valor anterior
                long v = raw;
                if (ax.Signed)
                {
                    if (ax.Bits >= 32) v = unchecked((int)raw);
                    else
                    {
                        long m = 1L << ax.Bits;
                        v &= m - 1;
                        if ((v & (m >> 1)) != 0) v -= m;
                    }
                }
                double n = (v - ax.Min) / (double)(ax.Max - ax.Min);
                if (n < 0) n = 0; else if (n > 1) n = 1;
                vals[i] = n;
            }

            ushort[] ub = usageBuf;
            if (ub != null)
            {
                uint count = (uint)ub.Length;
                if (Native.HidP_GetUsages(Native.HidP_Input, 9, 0, ub, ref count, pre, report, len) == Native.HIDP_STATUS_SUCCESS)
                {
                    bool[] sc = scratch, bt = Buttons;
                    Array.Clear(sc, 0, sc.Length);
                    for (int k = 0; k < count && k < ub.Length; k++)
                    {
                        int u = ub[k];
                        if (u > 0 && u < sc.Length) sc[u] = true;
                    }
                    for (int u = 1; u < bt.Length; u++)
                    {
                        if (sc[u] != bt[u])
                        {
                            bt[u] = sc[u];
                            if (sink != null) sink.OnButton(this, u, sc[u], t);
                        }
                    }
                }
            }
        }

        public void ReleaseAll(IButtonSink sink, long t)
        {
            for (int u = 1; u < Buttons.Length; u++)
            {
                if (Buttons[u])
                {
                    Buttons[u] = false;
                    if (sink != null) sink.OnButton(this, u, false, t);
                }
            }
        }

        static ushort U16(byte[] b, int o) { return BitConverter.ToUInt16(b, o); }
        static int I32(byte[] b, int o) { return BitConverter.ToInt32(b, o); }

        public static string AxisName(ushort page, int usage)
        {
            if (page == 1)
            {
                switch (usage)
                {
                    case 0x30: return "X";
                    case 0x31: return "Y";
                    case 0x32: return "Z";
                    case 0x33: return "Rx";
                    case 0x34: return "Ry";
                    case 0x35: return "Rz";
                    case 0x36: return "Slider";
                    case 0x37: return "Dial";
                    case 0x38: return "Rueda";
                }
            }
            else if (page == 2)
            {
                switch (usage)
                {
                    case 0xBA: return "Timón";
                    case 0xBB: return "Throttle";
                    case 0xC4: return "Acelerador";
                    case 0xC5: return "Freno";
                    case 0xC6: return "Embrague";
                    case 0xC8: return "Dirección";
                }
            }
            return string.Format("Eje {0:X2}:{1:X2}", page, usage);
        }

        /// <summary>Crea el dispositivo si es un joystick/volante/mando HID. Devuelve null si no lo es.</summary>
        public static HidDevice TryCreate(IntPtr handle)
        {
            IntPtr info = IntPtr.Zero, nameBuf = IntPtr.Zero, pre = IntPtr.Zero;
            try
            {
                uint size = 32;
                info = Marshal.AllocHGlobal(32);
                for (int i = 0; i < 32; i += 4) Marshal.WriteInt32(info, i, 0);
                Marshal.WriteInt32(info, 0, 32);
                if (Native.GetRawInputDeviceInfo(handle, Native.RIDI_DEVICEINFO, info, ref size) == uint.MaxValue) return null;
                if (Marshal.ReadInt32(info, 4) != (int)Native.RIM_TYPEHID) return null;
                int vid = Marshal.ReadInt32(info, 8);
                int pid = Marshal.ReadInt32(info, 12);
                ushort topPage = (ushort)Marshal.ReadInt16(info, 20);
                ushort topUsage = (ushort)Marshal.ReadInt16(info, 22);
                if (topPage != 1 || (topUsage != 4 && topUsage != 5 && topUsage != 8)) return null;

                string path = "";
                uint chars = 0;
                Native.GetRawInputDeviceInfo(handle, Native.RIDI_DEVICENAME, IntPtr.Zero, ref chars);
                if (chars > 0 && chars < 4096)
                {
                    nameBuf = Marshal.AllocHGlobal((int)(chars + 1) * 2);
                    if (Native.GetRawInputDeviceInfo(handle, Native.RIDI_DEVICENAME, nameBuf, ref chars) != uint.MaxValue)
                        path = Marshal.PtrToStringUni(nameBuf) ?? "";
                }

                uint psize = 0;
                Native.GetRawInputDeviceInfo(handle, Native.RIDI_PREPARSEDDATA, IntPtr.Zero, ref psize);
                if (psize == 0 || psize > (1u << 20)) return null;
                pre = Marshal.AllocHGlobal((int)psize);
                if (Native.GetRawInputDeviceInfo(handle, Native.RIDI_PREPARSEDDATA, pre, ref psize) == uint.MaxValue) return null;

                byte[] caps = new byte[64];
                if (Native.HidP_GetCaps(pre, caps) != Native.HIDP_STATUS_SUCCESS) return null;
                ushort nBtnCaps = U16(caps, 46);
                ushort nValCaps = U16(caps, 48);

                HidDevice dev = new HidDevice();
                dev.Handle = handle;
                dev.Vid = vid & 0xFFFF;
                dev.Pid = pid & 0xFFFF;
                dev.Path = path;
                dev.IsVJoy = dev.Vid == 0x1234 && dev.Pid == 0xBEAD;

                // ----- Ejes -----
                List<AxisInfo> axes = new List<AxisInfo>();
                Dictionary<int, int> seen = new Dictionary<int, int>();
                if (nValCaps > 0)
                {
                    byte[] vc = new byte[72 * nValCaps];
                    ushort n = nValCaps;
                    if (Native.HidP_GetValueCaps(Native.HidP_Input, vc, ref n, pre) == Native.HIDP_STATUS_SUCCESS)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            int o = i * 72;
                            ushort vpage = U16(vc, o);
                            ushort link = U16(vc, o + 6);
                            bool isRange = vc[o + 12] != 0;
                            int bits = U16(vc, o + 18);
                            int rcount = U16(vc, o + 20);
                            long lmin = I32(vc, o + 40);
                            long lmax = I32(vc, o + 44);
                            int umin = U16(vc, o + 56);
                            int umax = isRange ? U16(vc, o + 58) : umin;
                            // Sólo ejes reales: Generic Desktop (1), Simulation (2), Game Controls (5).
                            // Se descartan force feedback (0x0F), batería, datos del fabricante, etc.
                            if (vpage != 1 && vpage != 2 && vpage != 5) continue;
                            if (!isRange && rcount > 1) continue;    // arrays, no son ejes
                            if (bits <= 0 || bits > 32) continue;
                            bool signed = lmin < 0;
                            if (!signed && lmax <= lmin) lmax = bits >= 32 ? uint.MaxValue : (1L << bits) - 1; // descriptor mal formado
                            if (lmax - lmin < 8) continue;
                            for (int u = umin; u <= umax && u - umin < 64; u++)
                            {
                                if (vpage == 1 && u == 0x39) continue; // cruceta (hat)
                                int ck = (vpage << 16) | u;
                                int occ;
                                seen.TryGetValue(ck, out occ);
                                seen[ck] = occ + 1;
                                AxisInfo ax = new AxisInfo();
                                ax.Page = vpage;
                                ax.Usage = (ushort)u;
                                ax.Link = link;
                                ax.Bits = bits;
                                ax.Min = lmin;
                                ax.Max = lmax;
                                ax.Signed = signed;
                                ax.Key = string.Format("{0:X2}:{1:X2}:{2}", vpage, u, occ);
                                ax.Name = AxisName(vpage, u) + (occ > 0 ? " " + (occ + 1) : "");
                                axes.Add(ax);
                            }
                        }
                    }
                }
                dev.Axes = axes.ToArray();
                dev.AxisValues = new double[dev.Axes.Length];

                // ----- Botones -----
                int maxBtn = 0;
                if (nBtnCaps > 0)
                {
                    byte[] bc = new byte[72 * nBtnCaps];
                    ushort n = nBtnCaps;
                    if (Native.HidP_GetButtonCaps(Native.HidP_Input, bc, ref n, pre) == Native.HIDP_STATUS_SUCCESS)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            int o = i * 72;
                            ushort bpage = U16(bc, o);
                            bool isRange = bc[o + 12] != 0;
                            int umin = U16(bc, o + 56);
                            int umax = isRange ? U16(bc, o + 58) : umin;
                            if (bpage == 9 && umax > maxBtn) maxBtn = umax;
                        }
                    }
                }
                if (maxBtn > 256) maxBtn = 256;
                uint maxList = Native.HidP_MaxUsageListLength(Native.HidP_Input, 9, pre);
                if (maxBtn > 0 && maxList > 0)
                {
                    dev.usageBuf = new ushort[Math.Min(maxList, 512u)];
                    dev.Buttons = new bool[maxBtn + 1];
                    dev.scratch = new bool[maxBtn + 1];
                    dev.ButtonCount = maxBtn;
                }

                // ----- Identidad estable (sobrevive a reinicios y reconexiones) -----
                string up = path.ToUpperInvariant();
                int a = up.IndexOf('#');
                int b = a >= 0 ? up.IndexOf('#', a + 1) : -1;
                dev.Key = (a >= 0 && b > a) ? up.Substring(a + 1, b - a - 1) : string.Format("VID_{0:X4}&PID_{1:X4}", dev.Vid, dev.Pid);

                string prod = ReadProduct(path);
                dev.Name = prod ?? string.Format("Dispositivo {0:X4}:{1:X4}", dev.Vid, dev.Pid);
                if (dev.IsVJoy) dev.Name = (prod ?? "vJoy Device") + " (salida de SimBlip)";

                dev.Preparsed = pre;
                pre = IntPtr.Zero; // ahora es del dispositivo
                return dev;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (info != IntPtr.Zero) Marshal.FreeHGlobal(info);
                if (nameBuf != IntPtr.Zero) Marshal.FreeHGlobal(nameBuf);
                if (pre != IntPtr.Zero) Marshal.FreeHGlobal(pre);
            }
        }

        static string ReadProduct(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                // Acceso 0: sólo consulta, no interfiere con el juego ni con el force feedback.
                using (SafeFileHandle h = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return null;
                    byte[] buf = new byte[512];
                    if (!Native.HidD_GetProductString(h, buf, (uint)buf.Length)) return null;
                    string s = Encoding.Unicode.GetString(buf);
                    int z = s.IndexOf('\0');
                    if (z >= 0) s = s.Substring(0, z);
                    s = s.Trim();
                    return s.Length > 0 ? s : null;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
