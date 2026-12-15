using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class GetProjectLocationCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private GetProjectLocationEventHandler _handler => (GetProjectLocationEventHandler)Handler;

        public override string CommandName => "get_project_location";

        public GetProjectLocationCommand(UIApplication uiApp)
            : base(new GetProjectLocationEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var includeLevels = parameters?["includeLevels"]?.ToObject<bool?>() ?? true;
                _handler.SetParameters(includeLevels);

                if (!RaiseAndWaitForCompletion(15000))
                    throw new TimeoutException("Reading project location timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to read project location: {_handler.ErrorMessage}");

                return _handler.Result;
            }
        }
    }
}
