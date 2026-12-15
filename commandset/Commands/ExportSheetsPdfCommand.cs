using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class ExportSheetsPdfCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private ExportSheetsPdfEventHandler _handler => (ExportSheetsPdfEventHandler)Handler;

        public override string CommandName => "export_sheets_pdf";

        public ExportSheetsPdfCommand(UIApplication uiApp)
            : base(new ExportSheetsPdfEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var request = new ExportSheetsPdfRequest
                {
                    Confirm = parameters?["confirm"]?.ToObject<bool?>() ?? false,
                    Folder = parameters?["folder"]?.ToString(),
                    Overwrite = parameters?["overwrite"]?.ToObject<bool?>() ?? false
                };
                var template = parameters?["fileNameTemplate"]?.ToString();
                if (!string.IsNullOrWhiteSpace(template)) request.FileNameTemplate = template;
                var printer = parameters?["printer"]?.ToString();
                if (!string.IsNullOrWhiteSpace(printer)) request.Printer = printer;
                request.GhostscriptPath = parameters?["ghostscriptPath"]?.ToString();
                if (parameters?["sheetNumbers"] is JArray numbers)
                    foreach (var n in numbers) request.SheetNumbers.Add(n.ToString());
                if (parameters?["sheetIds"] is JArray ids)
                    foreach (var i in ids) request.SheetIds.Add(i.ToString());

                _handler.SetRequest(request);
                if (!RaiseAndWaitForCompletion(110000))
                    throw new TimeoutException("Exporting PDF timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to export PDF: {_handler.ErrorMessage}");
                return _handler.Result;
            }
        }
    }
}
