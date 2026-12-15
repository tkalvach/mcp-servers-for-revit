using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class ExportSheetsPdfRequest
    {
        public bool Confirm { get; set; }
        public List<string> SheetNumbers { get; } = new List<string>();
        public List<string> SheetIds { get; } = new List<string>();
        public string Folder { get; set; }
        public string FileNameTemplate { get; set; } = "{number}-{name}";
        public string Printer { get; set; } = "MCP PDF";
        public string GhostscriptPath { get; set; }
        public bool Overwrite { get; set; }
        public int TimeBudgetSeconds { get; set; } = 90;
    }

    /// <summary>
    /// Prints sheets to PDF through a Windows printer that writes PostScript into a file port
    /// (Revit 2020 has no PDF export) and converts the PostScript with Ghostscript. The paper
    /// is chosen from the size of the title block, so the PDF page matches the sheet format.
    /// Without confirm it only returns the plan. The state of the print manager is restored.
    /// </summary>
    public class ExportSheetsPdfEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private const double MmPerFoot = 304.8;
        private const string TempSettingName = "mcp_pdf_tmp";
        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        private ExportSheetsPdfRequest _request;

        public object Result { get; private set; }
        public string ErrorMessage { get; private set; }

        public void SetRequest(ExportSheetsPdfRequest request)
        {
            _request = request;
            Result = null;
            ErrorMessage = null;
            _resetEvent.Reset();
        }

        public bool WaitForCompletion(int timeoutMilliseconds = 10000)
        {
            return _resetEvent.WaitOne(timeoutMilliseconds);
        }

        public string GetName() => "Export sheets to PDF";

        public void Execute(UIApplication app)
        {
            try
            {
                Result = Run(app.ActiveUIDocument.Document);
            }
            catch (Exception ex)
            {
                ErrorMessage = ex.Message;
            }
            finally
            {
                _resetEvent.Set();
            }
        }

        private class SheetPlan
        {
            public ViewSheet Sheet;
            public double WidthMm, HeightMm;
            public string PaperName;   // null when the printer has no such paper
            public string WantedPaper;
            public string FileName;
            public string Problem;
        }

        private static readonly (string Name, double A, double B)[] Standard =
        {
            ("A0", 841, 1189), ("A1", 594, 841), ("A2", 420, 594), ("A3", 297, 420), ("A4", 210, 297)
        };

        private object Run(Document doc)
        {
            var req = _request;
            if (string.IsNullOrWhiteSpace(req.Folder) || !Path.IsPathRooted(req.Folder))
                throw new ArgumentException("folder must be an absolute path");

            var sheets = CollectSheets(doc, req);
            if (sheets.Count == 0)
                throw new ArgumentException("No sheets given and the active view is not a sheet");

            var pm = doc.PrintManager;
            var ps = pm.PrintSetup;
            string oldPrinter = pm.PrinterName;

            string gs = FindGhostscript(req.GhostscriptPath);
            string portFile = ReadPortFile(req.Printer);

            var problems = new List<string>();
            if (!System.Drawing.Printing.PrinterSettings.InstalledPrinters.Cast<string>().Contains(req.Printer))
                problems.Add($"Printer '{req.Printer}' is not installed");
            else if (portFile == null)
                problems.Add($"Printer '{req.Printer}' must use a port that is a file path (for example C:\\Temp\\mcp-print-out.ps), not FILE:");
            if (gs == null)
                problems.Add("Ghostscript (gswin64c.exe) not found, pass ghostscriptPath (it ships with PDF24)");

            // Paper sizes of the printer, read with the printer selected, restored right away.
            var papers = new List<string>();
            var restore = Snapshot(pm, ps);
            try
            {
                if (problems.Count == 0)
                {
                    SelectPrinter(pm, ps, req.Printer);
                    foreach (PaperSize p in pm.PaperSizes) papers.Add(p.Name);
                }
            }
            catch (Exception ex)
            {
                problems.Add($"Printer '{req.Printer}' could not be selected ({ex.Message}). Revit reads printers only at start, restart Revit after installing it");
            }
            finally
            {
                Restore(pm, ps, restore, oldPrinter);
            }

            var plans = sheets.Select(s => Plan(s, papers, req)).ToList();
            var existing = plans.Where(p => File.Exists(Path.Combine(req.Folder, p.FileName))).Select(p => p.FileName).ToList();

            var planView = plans.Select(p => new
            {
                sheetNumber = p.Sheet.SheetNumber,
                sheetName = p.Sheet.Name,
                sheetId = p.Sheet.Id.GetIntValue().ToString(),
                titleBlockMm = p.Problem == null || p.WidthMm > 0 ? $"{p.WidthMm} x {p.HeightMm}" : null,
                paper = p.PaperName ?? p.WantedPaper,
                file = Path.Combine(req.Folder, p.FileName),
                fileExists = File.Exists(Path.Combine(req.Folder, p.FileName)),
                problem = p.Problem
            }).ToList();

            bool blocked = problems.Count > 0 || plans.Any(p => p.Problem != null);
            if (!req.Confirm || blocked)
            {
                return new
                {
                    preview = true,
                    applied = false,
                    document = doc.Title,
                    printer = req.Printer,
                    ghostscript = gs,
                    problems,
                    existingFiles = existing,
                    sheets = planView,
                    note = blocked
                        ? "Nothing printed, fix the problems first"
                        : (existing.Count > 0 && !req.Overwrite
                            ? "Existing files would be skipped, pass overwrite=true to replace them. Pass confirm=true to print"
                            : "Pass confirm=true to print")
                };
            }

            Directory.CreateDirectory(req.Folder);
            var results = new List<object>();
            var remaining = new List<string>();
            var clock = Stopwatch.StartNew();

            restore = Snapshot(pm, ps);
            try
            {
                SelectPrinter(pm, ps, req.Printer);
                foreach (var plan in plans)
                {
                    string target = Path.Combine(req.Folder, plan.FileName);
                    if (File.Exists(target) && !req.Overwrite)
                    {
                        results.Add(new { sheetNumber = plan.Sheet.SheetNumber, file = target, status = "skipped, file exists" });
                        continue;
                    }
                    if (clock.Elapsed.TotalSeconds > req.TimeBudgetSeconds)
                    {
                        remaining.Add(plan.Sheet.SheetNumber);
                        continue;
                    }
                    try
                    {
                        results.Add(PrintSheet(doc, pm, ps, plan, portFile, gs, target));
                    }
                    catch (Exception ex)
                    {
                        results.Add(new { sheetNumber = plan.Sheet.SheetNumber, file = target, status = "failed: " + ex.Message });
                    }
                }
            }
            finally
            {
                Restore(pm, ps, restore, oldPrinter);
            }

            return new
            {
                preview = false,
                applied = true,
                document = doc.Title,
                results,
                remainingSheetNumbers = remaining,
                note = remaining.Count > 0 ? "Time budget used, call again with the remaining sheet numbers" : null
            };
        }

        private static object PrintSheet(Document doc, PrintManager pm, PrintSetup ps, SheetPlan plan, string portFile, string gs, string target)
        {
            if (File.Exists(portFile)) File.Delete(portFile);

            // PrintRange must be Select before the views of the sheet set can be assigned.
            pm.PrintRange = PrintRange.Select;
            var vss = pm.ViewSheetSetting;
            vss.CurrentViewSheetSet = vss.InSession;
            var set = new ViewSet();
            set.Insert(plan.Sheet);
            vss.CurrentViewSheetSet.Views = set;

            // Print settings are elements, so creating and deleting the temporary one needs a transaction.
            // It is rolled back at the end, so the model keeps no trace of it.
            using (var transaction = new Transaction(doc, "MCP PDF print setting"))
            {
                transaction.Start();
                try
                {
                    // Revit accepts large papers only on a stored print setting, not on the in-session one,
                    // so a temporary setting is saved, edited and deleted afterwards.
                    DeleteTempSetting(doc, ps);
                    ps.CurrentPrintSetting = ps.InSession;
                    ps.SaveAs(TempSettingName);
                    PrintSetting temp = null;
                    foreach (var id in doc.GetPrintSettingIds())
                        if (doc.GetElement(id) is PrintSetting candidate && candidate.Name == TempSettingName) temp = candidate;
                    if (temp == null) throw new InvalidOperationException("Temporary print setting was not created");
                    ps.CurrentPrintSetting = temp;
                    var par = temp.PrintParameters;
                    PaperSize paper = null;
                    foreach (PaperSize p in pm.PaperSizes) if (p.Name == plan.PaperName) paper = p;
                    par.PaperSize = paper ?? throw new InvalidOperationException($"Paper '{plan.PaperName}' not available");
                    par.ZoomType = ZoomType.Zoom;
                    par.Zoom = 100;
                    par.PageOrientation = plan.WidthMm >= plan.HeightMm ? PageOrientationType.Landscape : PageOrientationType.Portrait;
                    TrySet(() => par.PaperPlacement = PaperPlacementType.Center);
                    TrySet(() => par.MarginType = MarginType.NoMargin);
                    TrySet(() => par.HideCropBoundaries = true);
                    TrySet(() => par.HideScopeBoxes = true);
                    TrySet(() => par.HideReforWorkPlanes = true);
                    TrySet(() => par.HideUnreferencedViewTags = true);
                    TrySet(() => par.ColorDepth = ColorDepthType.Color);
                    ps.Save();
                    pm.Apply();
                    if (!pm.SubmitPrint())
                        throw new InvalidOperationException("Revit refused the print job");
                    WaitForPostScript(portFile);
                }
                finally
                {
                    DeleteTempSetting(doc, ps);
                    transaction.RollBack();
                }
            }

            string tempPdf = Path.Combine(Path.GetDirectoryName(portFile), "mcp-print-out.pdf");
            if (File.Exists(tempPdf)) File.Delete(tempPdf);
            RunGhostscript(gs, portFile, tempPdf);
            try { File.Delete(portFile); } catch { }
            if (File.Exists(target)) File.Delete(target);
            File.Move(tempPdf, target);

            var (pageW, pageH) = ReadPdfPageMm(target);
            return new
            {
                sheetNumber = plan.Sheet.SheetNumber,
                file = target,
                bytes = new FileInfo(target).Length,
                paper = plan.PaperName,
                titleBlockMm = $"{plan.WidthMm} x {plan.HeightMm}",
                pdfPageMm = $"{pageW} x {pageH}",
                status = "ok"
            };
        }

        private static void TrySet(Action set)
        {
            try { set(); } catch { }
        }

        private static void DeleteTempSetting(Document doc, PrintSetup ps)
        {
            foreach (var id in doc.GetPrintSettingIds())
            {
                if (doc.GetElement(id) is PrintSetting setting && setting.Name == TempSettingName)
                {
                    try { ps.CurrentPrintSetting = setting; ps.Delete(); } catch { }
                }
            }
            try { ps.CurrentPrintSetting = ps.InSession; } catch { }
        }

        private static void WaitForPostScript(string portFile)
        {
            var clock = Stopwatch.StartNew();
            long lastLength = -1;
            int stable = 0;
            while (clock.Elapsed.TotalSeconds < 60)
            {
                Thread.Sleep(500);
                if (!File.Exists(portFile)) continue;
                long length;
                try { length = new FileInfo(portFile).Length; } catch { continue; }
                if (length > 0 && length == lastLength) stable++; else stable = 0;
                lastLength = length;
                if (stable >= 2 && TailHasEof(portFile)) return;
            }
            throw new TimeoutException("The printer did not finish writing the PostScript file in 60 s");
        }

        private static bool TailHasEof(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int count = (int)Math.Min(stream.Length, 4096);
                    stream.Seek(-count, SeekOrigin.End);
                    var buffer = new byte[count];
                    int read = stream.Read(buffer, 0, count);
                    return Encoding.ASCII.GetString(buffer, 0, read).Contains("%%EOF");
                }
            }
            catch
            {
                return false;
            }
        }

        private static void RunGhostscript(string gs, string input, string output)
        {
            var info = new ProcessStartInfo(gs, $"-q -dBATCH -dNOPAUSE -sDEVICE=pdfwrite -sOutputFile=\"{output}\" \"{input}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            using (var process = Process.Start(info))
            {
                string err = process.StandardError.ReadToEnd();
                process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(60000))
                {
                    try { process.Kill(); } catch { }
                    throw new TimeoutException("Ghostscript did not finish in 60 s");
                }
                if (process.ExitCode != 0 || !File.Exists(output))
                    throw new InvalidOperationException("Ghostscript failed: " + err);
            }
        }

        private static (double, double) ReadPdfPageMm(string path)
        {
            string text = Encoding.GetEncoding("ISO-8859-1").GetString(File.ReadAllBytes(path));
            var box = Regex.Match(text, @"/MediaBox\s*\[\s*([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)\s*\]");
            if (!box.Success) return (0, 0);
            double ToD(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            double w = (ToD(box.Groups[3].Value) - ToD(box.Groups[1].Value)) * 25.4 / 72.0;
            double h = (ToD(box.Groups[4].Value) - ToD(box.Groups[2].Value)) * 25.4 / 72.0;
            var rotate = Regex.Match(text, @"/Rotate\s+(\d+)");
            if (rotate.Success && (int.Parse(rotate.Groups[1].Value) / 90) % 2 == 1) { var t = w; w = h; h = t; }
            return (Math.Round(w), Math.Round(h));
        }

        // The state of the print manager that the export changes.
        private class PrintState
        {
            public bool WasInSession;
            public PrintSetting Setting;
        }

        private static PrintState Snapshot(PrintManager pm, PrintSetup ps)
        {
            var state = new PrintState();
            try
            {
                var current = ps.CurrentPrintSetting;
                state.WasInSession = current is InSessionPrintSetting;
                state.Setting = current as PrintSetting;
            }
            catch
            {
                state.WasInSession = true;
            }
            return state;
        }

        // A stored print setting can be incompatible with the virtual printer, so the in-session one is used.
        private static void SelectPrinter(PrintManager pm, PrintSetup ps, string printer)
        {
            ps.CurrentPrintSetting = ps.InSession;
            pm.SelectNewPrintDriver(printer);
            pm.Apply();
            ps.CurrentPrintSetting = ps.InSession;
        }

        private static void Restore(PrintManager pm, PrintSetup ps, PrintState state, string oldPrinter)
        {
            try
            {
                if (pm.PrinterName != oldPrinter)
                {
                    try { ps.CurrentPrintSetting = ps.InSession; } catch { }
                    pm.SelectNewPrintDriver(oldPrinter);
                    pm.Apply();
                }
            }
            catch { }
            try
            {
                pm.PrintRange = PrintRange.Current;
                pm.PrintToFile = false;
                pm.Apply();
            }
            catch { }
            // A stored setting made for another printer (for example one from pdfFactory) makes Revit show a
            // warning when it is selected again, so only the in-session setting is selected.
            try { ps.CurrentPrintSetting = ps.InSession; } catch { }
        }

        private static List<ViewSheet> CollectSheets(Document doc, ExportSheetsPdfRequest req)
        {
            var result = new List<ViewSheet>();
            var all = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => !s.IsTemplate).ToList();
            foreach (var number in req.SheetNumbers)
            {
                var sheet = all.FirstOrDefault(s => string.Equals(s.SheetNumber, number, StringComparison.OrdinalIgnoreCase));
                if (sheet == null) throw new ArgumentException($"Sheet with number '{number}' not found");
                if (!result.Contains(sheet)) result.Add(sheet);
            }
            foreach (var id in req.SheetIds)
            {
                if (!long.TryParse(id, out var value)) throw new ArgumentException($"Invalid sheet id '{id}'");
                var sheet = all.FirstOrDefault(s => s.Id.GetIntValue() == value);
                if (sheet == null) throw new ArgumentException($"Sheet with id '{id}' not found");
                if (!result.Contains(sheet)) result.Add(sheet);
            }
            if (result.Count == 0 && doc.ActiveView is ViewSheet active) result.Add(active);
            return result;
        }

        private SheetPlan Plan(ViewSheet sheet, List<string> papers, ExportSheetsPdfRequest req)
        {
            var plan = new SheetPlan { Sheet = sheet, FileName = BuildFileName(sheet, req.FileNameTemplate) };
            var blocks = new FilteredElementCollector(sheet.Document, sheet.Id)
                .OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().ToElements();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var block in blocks)
            {
                var box = block.get_BoundingBox(sheet);
                if (box == null) continue;
                minX = Math.Min(minX, box.Min.X); minY = Math.Min(minY, box.Min.Y);
                maxX = Math.Max(maxX, box.Max.X); maxY = Math.Max(maxY, box.Max.Y);
            }
            if (minX == double.MaxValue)
            {
                plan.Problem = "Sheet has no title block, its format is unknown";
                return plan;
            }
            plan.WidthMm = Math.Round((maxX - minX) * MmPerFoot);
            plan.HeightMm = Math.Round((maxY - minY) * MmPerFoot);

            double a = Math.Min(plan.WidthMm, plan.HeightMm), b = Math.Max(plan.WidthMm, plan.HeightMm);
            foreach (var (name, sa, sb) in Standard)
            {
                if (Math.Abs(a - sa) <= 2 && Math.Abs(b - sb) <= 2 && papers.Contains(name))
                {
                    plan.PaperName = name;
                    plan.WantedPaper = name;
                    return plan;
                }
            }
            string direct = $"PS_{plan.WidthMm}x{plan.HeightMm}";
            string swapped = $"PS_{plan.HeightMm}x{plan.WidthMm}";
            plan.WantedPaper = direct;
            if (papers.Contains(direct)) plan.PaperName = direct;
            else if (papers.Contains(swapped)) plan.PaperName = swapped;
            else if (papers.Count > 0)
                plan.Problem = $"The printer has no paper for {plan.WidthMm} x {plan.HeightMm} mm. Add a Windows paper form named {direct} (width x height in mm) to the print server and restart Revit";
            return plan;
        }

        private static string BuildFileName(ViewSheet sheet, string template)
        {
            string name = (string.IsNullOrWhiteSpace(template) ? "{number}-{name}" : template)
                .Replace("{number}", sheet.SheetNumber)
                .Replace("{name}", sheet.Name);
            name = Regex.Replace(name, @"\s*-\s*", "-");
            name = Regex.Replace(name, @"\s+", "-");
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim('-', '.', ' ');
            return (name.Length == 0 ? "sheet" : name) + ".pdf";
        }

        private static string FindGhostscript(string given)
        {
            if (!string.IsNullOrWhiteSpace(given)) return File.Exists(given) ? given : null;
            foreach (var path in new[]
            {
                @"C:\Program Files\PDF24\gs\bin\gswin64c.exe",
                @"C:\Program Files (x86)\PDF24\gs\bin\gswin64c.exe"
            })
                if (File.Exists(path)) return path;
            return null;
        }

        // The port of the printer must be a file path, then every job is written to that file.
        private static string ReadPortFile(string printer)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers\" + printer))
                {
                    var port = key?.GetValue("Port") as string;
                    if (port == null) return null;
                    port = port.Split(',')[0].Trim();
                    return Path.IsPathRooted(port) && !port.Equals("FILE:", StringComparison.OrdinalIgnoreCase) ? port : null;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
