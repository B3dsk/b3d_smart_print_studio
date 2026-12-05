using System;
using System.IO;
namespace B3D.SmartPrint.Core.Storage;
public static class AppPaths {
 public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"B3D","SmartPrintStudio");
 public static string Logs => Ensure("logs");
 public static string Reports => Ensure("reports");
 public static string Cache => Ensure("cache");
 public static string Config => Ensure("config");
 static string Ensure(string segment){var path=Path.Combine(Root,segment);Directory.CreateDirectory(path);return path;}
}
