using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace SimBlip
{
    /// <summary>Todos los ajustes de un perfil. Se guardan como texto clave=valor.</summary>
    internal sealed class Settings
    {
        // Modo: 1 = golpe de gas al reducir, 2 = embrague al subir, 3 = ambos
        public int Mode = 3;

        // Golpe de gas (reducir)
        public int BlipLevel = 60;
        public int BlipDurationMs = 110;
        public int BlipDelayMs = 0;
        public int BlipRampMs = 10;
        public bool ClutchOnDownshift = false;
        public int ClutchDownLevel = 100;
        public int ClutchDownMs = 120;

        // Embrague (subir)
        public int ClutchUpLevel = 100;
        public int ClutchUpMs = 70;
        public bool CutOnUpshift = false;
        public int CutMs = 50;

        // Entradas
        public int DebounceMs = 20;
        public int DeadzonePct = 2;

        // Cambios reenviados por vJoy
        public bool ForwardShifts = false;
        public int ShiftUpDelayMs = 10;
        public int ShiftDownDelayMs = 0;
        public int ShiftPulseMs = 50;

        // Salida vJoy
        public int VJoyId = 1;
        public int VJoyThrottleAxis = 0x30;
        public int VJoyClutchAxis = 0x31;
        public int VJoyBtnUp = 1;
        public int VJoyBtnDown = 2;

        // General
        public bool Beep = true;
        public bool MinimizeToTray = false;

        // Asignaciones
        public string UpDev = "", UpDevName = "";
        public int UpBtn = 0;
        public string DownDev = "", DownDevName = "";
        public int DownBtn = 0;
        public string ToggleDev = "", ToggleDevName = "";
        public int ToggleBtn = 0;
        public string ThrDev = "", ThrDevName = "", ThrAxis = "", ThrAxisName = "";
        public double ThrRest = 0, ThrFull = 1;
        public string CluDev = "", CluDevName = "", CluAxis = "", CluAxisName = "";
        public double CluRest = 0, CluFull = 1;

        public Settings Clone()
        {
            return (Settings)MemberwiseClone();
        }

        static int C(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
        static double C(double v) { if (double.IsNaN(v) || double.IsInfinity(v)) return 0; return v < 0 ? 0 : (v > 1 ? 1 : v); }

        public void Clamp()
        {
            Mode = C(Mode, 1, 3);
            BlipLevel = C(BlipLevel, 0, 100);
            BlipDurationMs = C(BlipDurationMs, 5, 1000);
            BlipDelayMs = C(BlipDelayMs, 0, 200);
            BlipRampMs = C(BlipRampMs, 0, 200);
            ClutchDownLevel = C(ClutchDownLevel, 0, 100);
            ClutchDownMs = C(ClutchDownMs, 5, 1000);
            ClutchUpLevel = C(ClutchUpLevel, 0, 100);
            ClutchUpMs = C(ClutchUpMs, 5, 1000);
            CutMs = C(CutMs, 5, 500);
            DebounceMs = C(DebounceMs, 0, 200);
            DeadzonePct = C(DeadzonePct, 0, 20);
            ShiftUpDelayMs = C(ShiftUpDelayMs, 0, 200);
            ShiftDownDelayMs = C(ShiftDownDelayMs, 0, 200);
            ShiftPulseMs = C(ShiftPulseMs, 10, 500);
            VJoyId = C(VJoyId, 1, 16);
            VJoyThrottleAxis = C(VJoyThrottleAxis, 0x30, 0x37);
            VJoyClutchAxis = C(VJoyClutchAxis, 0x30, 0x37);
            VJoyBtnUp = C(VJoyBtnUp, 1, 128);
            VJoyBtnDown = C(VJoyBtnDown, 1, 128);
            ThrRest = C(ThrRest); ThrFull = C(ThrFull);
            CluRest = C(CluRest); CluFull = C(CluFull);
            foreach (FieldInfo f in Fields())
                if (f.FieldType == typeof(string) && f.GetValue(this) == null) f.SetValue(this, "");
        }

        static FieldInfo[] Fields()
        {
            return typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance);
        }

        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# Perfil de SimBlip\r\n");
            foreach (FieldInfo f in Fields())
            {
                object v = f.GetValue(this);
                string s;
                if (v is double) s = ((double)v).ToString("R", CultureInfo.InvariantCulture);
                else if (v is bool) s = (bool)v ? "1" : "0";
                else s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
                s = s.Replace("\r", " ").Replace("\n", " ");
                sb.Append(f.Name).Append('=').Append(s).Append("\r\n");
            }
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static Settings Load(string path)
        {
            Settings s = new Settings();
            Dictionary<string, FieldInfo> map = new Dictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (FieldInfo f in Fields()) map[f.Name] = f;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                FieldInfo fi;
                if (!map.TryGetValue(line.Substring(0, eq).Trim(), out fi)) continue;
                string val = line.Substring(eq + 1);
                try
                {
                    if (fi.FieldType == typeof(int)) fi.SetValue(s, int.Parse(val.Trim(), CultureInfo.InvariantCulture));
                    else if (fi.FieldType == typeof(double)) fi.SetValue(s, double.Parse(val.Trim(), CultureInfo.InvariantCulture));
                    else if (fi.FieldType == typeof(bool)) fi.SetValue(s, val.Trim() == "1" || val.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (fi.FieldType == typeof(string)) fi.SetValue(s, val);
                }
                catch { /* valor corrupto: se queda el predeterminado */ }
            }
            s.Clamp();
            return s;
        }
    }

    /// <summary>Perfiles en %APPDATA%\SimBlip\perfiles\*.ini</summary>
    internal static class Profiles
    {
        public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SimBlip");
        public static readonly string Dir = Path.Combine(Root, "perfiles");

        static string FileOf(string name) { return Path.Combine(Dir, name + ".ini"); }

        public static string Sanitize(string name)
        {
            if (name == null) return "";
            StringBuilder sb = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char ch in name.Trim())
                if (Array.IndexOf(bad, ch) < 0) sb.Append(ch);
            string s = sb.ToString().Trim().TrimEnd('.');
            if (s.Length > 40) s = s.Substring(0, 40);
            return s;
        }

        public static List<string> List()
        {
            List<string> l = new List<string>();
            try
            {
                Directory.CreateDirectory(Dir);
                foreach (string f in Directory.GetFiles(Dir, "*.ini"))
                    l.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            l.Sort(StringComparer.CurrentCultureIgnoreCase);
            return l;
        }

        public static void EnsureDefault()
        {
            if (List().Count == 0)
            {
                try { Save("Assetto Corsa", new Settings()); } catch (Exception ex) { Log.Write("No se pudo crear el perfil: " + ex.Message); }
            }
        }

        public static bool Exists(string name)
        {
            return !string.IsNullOrEmpty(name) && File.Exists(FileOf(name));
        }

        public static Settings Load(string name)
        {
            try { return Settings.Load(FileOf(name)); }
            catch (Exception ex) { Log.Write("Perfil ilegible " + name + ": " + ex.Message); return new Settings(); }
        }

        public static void Save(string name, Settings s)
        {
            Directory.CreateDirectory(Dir);
            s.Save(FileOf(name));
        }

        public static void Delete(string name)
        {
            try { File.Delete(FileOf(name)); } catch { }
        }

        public static string LastName
        {
            get
            {
                try { return File.ReadAllText(Path.Combine(Root, "ultimo_perfil.txt"), Encoding.UTF8).Trim(); }
                catch { return ""; }
            }
            set
            {
                try { Directory.CreateDirectory(Root); File.WriteAllText(Path.Combine(Root, "ultimo_perfil.txt"), value ?? "", new UTF8Encoding(false)); }
                catch { }
            }
        }
    }

    internal static class Log
    {
        static readonly object sync = new object();

        public static void Write(string msg)
        {
            try
            {
                lock (sync)
                {
                    Directory.CreateDirectory(Profiles.Root);
                    string p = Path.Combine(Profiles.Root, "simblip.log");
                    FileInfo fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 1000000) fi.Delete();
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine);
                }
            }
            catch { }
        }
    }
}
