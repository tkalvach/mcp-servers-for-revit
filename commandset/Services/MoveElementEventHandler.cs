using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class MoveElementEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private const double MmPerFoot = 304.8;

        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        private string[] _elementIds;
        private XYZ _offset;

        public object Result { get; private set; }
        public string ErrorMessage { get; private set; }

        public void SetParameters(string[] elementIds, double xMm, double yMm, double zMm)
        {
            _elementIds = elementIds;
            _offset = new XYZ(xMm / MmPerFoot, yMm / MmPerFoot, zMm / MmPerFoot);
            Result = null;
            ErrorMessage = null;
            _resetEvent.Reset();
        }

        public bool WaitForCompletion(int timeoutMilliseconds = 10000)
        {
            return _resetEvent.WaitOne(timeoutMilliseconds);
        }

        public void Execute(UIApplication app)
        {
            try
            {
                var doc = app.ActiveUIDocument.Document;

                // All or nothing: one bad ID must not leave the model half moved
                var elements = new List<Element>();
                foreach (var idText in _elementIds)
                {
                    var element = int.TryParse(idText, out var value) ? doc.GetElement(new ElementId(value)) : null;
                    if (element == null)
                        throw new ArgumentException($"Element {idText} does not exist");
                    if (element.Pinned)
                        throw new InvalidOperationException($"Element {idText} is pinned, unpin it first");
                    elements.Add(element);
                }

                var before = elements.Select(BoundingBoxMm).ToList();
                var failures = new FailureCollector();

                using (var transaction = new Transaction(doc, "Move Elements"))
                {
                    transaction.Start();

                    // Report Revit failures to the caller instead of opening a modal dialog
                    var options = transaction.GetFailureHandlingOptions();
                    options.SetFailuresPreprocessor(failures);
                    transaction.SetFailureHandlingOptions(options);

                    ElementTransformUtils.MoveElements(doc, elements.Select(e => e.Id).ToList(), _offset);

                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(failures.Errors.Count > 0
                            ? string.Join("; ", failures.Errors)
                            : "Revit rolled back the move");
                }

                Result = new
                {
                    moved = elements.Count,
                    elements = elements.Select((e, i) => new
                    {
                        id = e.Id.GetIntValue(),
                        name = e.Name,
                        boundingBoxBeforeMm = before[i],
                        boundingBoxAfterMm = BoundingBoxMm(e)
                    }).ToList(),
                    warnings = failures.Warnings
                };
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

        public string GetName()
        {
            return "Move elements";
        }

        private static object BoundingBoxMm(Element element)
        {
            var box = element.get_BoundingBox(null);
            if (box == null)
                return null;

            return new
            {
                min = PointMm(box.Min),
                max = PointMm(box.Max)
            };
        }

        private static object PointMm(XYZ point)
        {
            return new
            {
                x = Math.Round(point.X * MmPerFoot, 2),
                y = Math.Round(point.Y * MmPerFoot, 2),
                z = Math.Round(point.Z * MmPerFoot, 2)
            };
        }

        private class FailureCollector : IFailuresPreprocessor
        {
            public List<string> Warnings { get; } = new List<string>();
            public List<string> Errors { get; } = new List<string>();

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                foreach (var failure in accessor.GetFailureMessages())
                {
                    if (failure.GetSeverity() == FailureSeverity.Warning)
                    {
                        Warnings.Add(failure.GetDescriptionText());
                        accessor.DeleteWarning(failure);
                    }
                    else
                    {
                        Errors.Add(failure.GetDescriptionText());
                    }
                }

                return Errors.Count > 0
                    ? FailureProcessingResult.ProceedWithRollBack
                    : FailureProcessingResult.Continue;
            }
        }
    }
}
