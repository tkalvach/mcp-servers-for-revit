using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services;
using RevitMCPSDK.API.Base;

namespace RevitMCPCommandSet.Commands
{
    public class SetTypeParametersCommand : ExternalEventCommandBase
    {
        private static readonly object _executionLock = new object();
        private SetTypeParametersEventHandler _handler => (SetTypeParametersEventHandler)Handler;

        public override string CommandName => "set_type_parameters";

        public SetTypeParametersCommand(UIApplication uiApp)
            : base(new SetTypeParametersEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            lock (_executionLock)
            {
                var changes = parameters?["changes"] as JArray;
                if (changes == null || changes.Count == 0)
                    throw new ArgumentException("The list of changes cannot be empty");

                var parsed = new List<TypeParameterChange>();
                foreach (var change in changes)
                {
                    var id = change["elementId"]?.ToString();
                    if (string.IsNullOrEmpty(id))
                        throw new ArgumentException("Every change needs an elementId");
                    var values = change["parameters"] as JObject;
                    if (values == null || !values.HasValues)
                        throw new ArgumentException($"Element {id} has no parameters to set");

                    var dict = new Dictionary<string, string>();
                    foreach (var property in values.Properties())
                        dict[property.Name] = property.Value.Type == JTokenType.Null ? "" : property.Value.ToString();
                    parsed.Add(new TypeParameterChange { ElementId = id, Values = dict });
                }

                _handler.SetParameters(parsed);

                if (!RaiseAndWaitForCompletion(15000))
                    throw new TimeoutException("Setting type parameters timed out");
                if (_handler.ErrorMessage != null)
                    throw new Exception($"Failed to set type parameters: {_handler.ErrorMessage}");

                return _handler.Result;
            }
        }
    }
}
