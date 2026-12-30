global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Text;
global using System.Text.RegularExpressions;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using System.Globalization;
global using System.IO;
global using System.IO.Compression;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Diagnostics;
global using static ChaosLens.Common;

namespace ChaosLens;

public static class Common
{
    public const string League = "Conquerors of Wraeclast";
    public const string Slug = "conquerors-of-wraeclast";
    internal static string LocalStamp(DateTimeOffset time) => time.ToLocalTime().ToString("dd.MM · HH:mm");
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChaosLens");
    public static string Num(double n) => n is > 0 and < 0.1 ? n.ToString(n < .001 ? "0.#######" : "0.####", CultureInfo.InvariantCulture) : n.ToString("0.##", CultureInfo.InvariantCulture);
    public static string Price(double n)
    {
        string amount = Num(n);
        int i = (int)Math.Round(n);
        return amount + (amount.Contains('.') ? " хаоса" : i % 100 is >= 11 and <= 14 ? " хаосов" : (i % 10) switch { 1 => " хаос", 2 or 3 or 4 => " хаоса", _ => " хаосов" });
    }
    public static double Number(string s) => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : 0;
    public static string Clean(string s) => s.Trim().ToLowerInvariant().Replace('ё', 'е');
    public static void Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".new";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, true);
    }
}
