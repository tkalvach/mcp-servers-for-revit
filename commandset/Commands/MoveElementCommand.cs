using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class MoveElementCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private MoveElementEventHandler _handler => (MoveElementEventHandler)Handler;

        public override string CommandName => "move_element";

        public MoveElementCommand(UIApplication uiApp)
            : base(new MoveElementEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var elementIds = parameters?["elementIds"]?.ToObject<string[]>();
                if (elementIds == null || elementIds.Length == 0)
                    throw new ArgumentException("The element ID list cannot be empty");

                var x = parameters["x"]?.ToObject<double>() ?? 0;
                var y = parameters["y"]?.ToObject<double>() ?? 0;
                var z = parameters["z"]?.ToObject<double>() ?? 0;
                if (x == 0 && y == 0 && z == 0)
                    throw new ArgumentException("The offset is zero, give x, y or z in millimeters");

                _handler.SetParameters(elementIds, x, y, z);

                if (!RaiseAndWaitForCompletion(15000))
                    throw new TimeoutException("Moving elements timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to move elements: {_handler.ErrorMessage}");

                return _handler.Result;
            }
        }
    }
}
