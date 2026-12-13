using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class FlipInstanceCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private FlipInstanceEventHandler _handler => (FlipInstanceEventHandler)Handler;

        public override string CommandName => "flip_instance";

        public FlipInstanceCommand(UIApplication uiApp)
            : base(new FlipInstanceEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var elementIds = parameters?["elementIds"]?.ToObject<string[]>();
                if (elementIds == null || elementIds.Length == 0)
                    throw new ArgumentException("The element ID list cannot be empty");

                var flipHand = parameters["flipHand"]?.ToObject<bool>() ?? false;
                var flipFacing = parameters["flipFacing"]?.ToObject<bool>() ?? false;
                if (!flipHand && !flipFacing)
                    throw new ArgumentException("Set flipHand and/or flipFacing to true");

                _handler.SetParameters(elementIds, flipHand, flipFacing);

                if (!RaiseAndWaitForCompletion(15000))
                    throw new TimeoutException("Flipping instances timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to flip instances: {_handler.ErrorMessage}");

                return _handler.Result;
            }
        }
    }
}
