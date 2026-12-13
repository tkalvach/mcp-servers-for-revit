using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class GetElementInfoCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private GetElementInfoEventHandler _handler => (GetElementInfoEventHandler)Handler;

        public override string CommandName => "get_element_info";

        public GetElementInfoCommand(UIApplication uiApp)
            : base(new GetElementInfoEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var elementIds = parameters?["elementIds"]?.ToObject<string[]>();
                if (elementIds == null || elementIds.Length == 0)
                    throw new ArgumentException("The element ID list cannot be empty");

                _handler.SetParameters(elementIds);

                if (!RaiseAndWaitForCompletion(15000))
                    throw new TimeoutException("Reading element info timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to read elements: {_handler.ErrorMessage}");

                return _handler.Result;
            }
        }
    }
}
