using Autodesk.Revit.UI;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class GetProjectLocationEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        private bool _includeLevels;

        public object Result { get; private set; }
        public string ErrorMessage { get; private set; }

        public void SetParameters(bool includeLevels)
        {
            _includeLevels = includeLevels;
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
                Result = ProjectLocationUtils.Describe(app.ActiveUIDocument.Document, _includeLevels);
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
            return "Get project location";
        }
    }
}
