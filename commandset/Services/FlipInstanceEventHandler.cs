using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class FlipInstanceEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        private string[] _elementIds;
        private bool _flipHand;
        private bool _flipFacing;

        public object Result { get; private set; }
        public string ErrorMessage { get; private set; }

        public void SetParameters(string[] elementIds, bool flipHand, bool flipFacing)
        {
            _elementIds = elementIds;
            _flipHand = flipHand;
            _flipFacing = flipFacing;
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

                // All or nothing: check every element before the first change
                var instances = new List<FamilyInstance>();
                foreach (var element in ElementInfoUtils.GetElements(doc, _elementIds))
                {
                    var instance = element as FamilyInstance;
                    if (instance == null)
                        throw new ArgumentException($"Element {element.Id} is not a family instance");
                    if (_flipHand && !instance.CanFlipHand)
                        throw new InvalidOperationException($"Element {element.Id} cannot flip its hand");
                    if (_flipFacing && !instance.CanFlipFacing)
                        throw new InvalidOperationException($"Element {element.Id} cannot flip its facing");
                    instances.Add(instance);
                }

                var before = instances.Select(ElementInfoUtils.Describe).ToList();

                using (var transaction = new Transaction(doc, "Flip Instances"))
                {
                    transaction.Start();

                    // Only the flip controls of the instance, never mirroring
                    foreach (var instance in instances)
                    {
                        if (_flipHand)
                            instance.flipHand();
                        if (_flipFacing)
                            instance.flipFacing();
                    }

                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit rolled back the flip");
                }

                Result = new
                {
                    flipped = instances.Count,
                    before,
                    after = instances.Select(ElementInfoUtils.Describe).ToList()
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
            return "Flip instances";
        }
    }
}
