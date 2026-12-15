using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class SetProjectLocationCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private SetProjectLocationEventHandler _handler => (SetProjectLocationEventHandler)Handler;

        public override string CommandName => "set_project_location";

        public SetProjectLocationCommand(UIApplication uiApp)
            : base(new SetProjectLocationEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var request = new ProjectLocationRequest
                {
                    Confirm = parameters?["confirm"]?.Value<bool>() ?? false
                };

                if (parameters?["sharedCoordinates"] is JObject shared && shared.HasValues)
                {
                    request.EastWestMm = shared["eastWestMm"]?.Value<double>();
                    request.NorthSouthMm = shared["northSouthMm"]?.Value<double>();
                    request.ElevationMm = shared["elevationMm"]?.Value<double>();
                    request.AngleToTrueNorthDeg = shared["angleToTrueNorthDeg"]?.Value<double>();
                }

                if (parameters?["levelBases"] is JArray bases)
                {
                    foreach (var item in bases)
                    {
                        var id = item["elementId"]?.ToString();
                        var elevationBase = item["elevationBase"]?.ToString();
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(elevationBase))
                            throw new ArgumentException("Every level base change needs elementId and elevationBase");
                        request.LevelBases.Add(new LevelBaseChange { ElementId = id, ElevationBase = elevationBase });
                    }
                }

                if (!request.HasSharedCoordinates && request.LevelBases.Count == 0)
                    throw new ArgumentException("Nothing to change: give sharedCoordinates and/or levelBases");

                _handler.SetRequest(request);

                if (!RaiseAndWaitForCompletion(15000))
                    throw new TimeoutException("Setting the project location timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to set the project location: {_handler.ErrorMessage}");

                return _handler.Result;
            }
        }
    }
}
