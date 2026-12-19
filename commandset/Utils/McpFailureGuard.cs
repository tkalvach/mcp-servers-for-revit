using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace RevitMCPCommandSet.Utils
{
    /// <summary>
    /// Keeps Revit from opening modal failure dialogs while MCP code runs. Warnings are removed and
    /// collected; errors are collected and their transaction is rolled back. Errors are never resolved
    /// automatically, because a resolution may delete elements. Other dialogs are only recorded.
    /// Works for every transaction committed while the guard is alive, including ones opened by the code.
    /// </summary>
    public sealed class McpFailureGuard : IDisposable
    {
        private readonly UIApplication _app;

        public List<string> Warnings { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
        public List<string> Dialogs { get; } = new List<string>();

        public McpFailureGuard(UIApplication app)
        {
            _app = app;
            _app.Application.FailuresProcessing += OnFailuresProcessing;
            _app.DialogBoxShowing += OnDialogBoxShowing;
        }

        /// <summary>
        /// Options for a transaction opened by the plugin: no forced modal dialog, and failures
        /// are discarded silently when the transaction is rolled back.
        /// </summary>
        public static FailureHandlingOptions Quiet(Transaction transaction)
        {
            var options = transaction.GetFailureHandlingOptions();
            options.SetForcedModalHandling(false);
            options.SetClearAfterRollback(true);
            return options;
        }

        private void OnFailuresProcessing(object sender, FailuresProcessingEventArgs e)
        {
            var accessor = e.GetFailuresAccessor();
            var hasError = false;

            foreach (var failure in accessor.GetFailureMessages())
            {
                var ids = string.Join(", ", failure.GetFailingElementIds().Select(i => i.IntegerValue));
                var text = failure.GetDescriptionText() + (ids.Length > 0 ? $" [ids: {ids}]" : "");

                if (failure.GetSeverity() == FailureSeverity.Warning)
                {
                    Warnings.Add(text);
                    accessor.DeleteWarning(failure);
                }
                else
                {
                    Errors.Add(text);
                    hasError = true;
                }
            }

            if (!hasError) return;

            var options = accessor.GetFailureHandlingOptions();
            options.SetForcedModalHandling(false);
            options.SetClearAfterRollback(true);
            accessor.SetFailureHandlingOptions(options);
            e.SetProcessingResult(FailureProcessingResult.ProceedWithRollBack);
        }

        private void OnDialogBoxShowing(object sender, DialogBoxShowingEventArgs e)
        {
            Dialogs.Add(e is TaskDialogShowingEventArgs task ? $"{task.DialogId}: {task.Message}" : e.DialogId);
        }

        public void Dispose()
        {
            _app.Application.FailuresProcessing -= OnFailuresProcessing;
            _app.DialogBoxShowing -= OnDialogBoxShowing;
        }
    }
}
