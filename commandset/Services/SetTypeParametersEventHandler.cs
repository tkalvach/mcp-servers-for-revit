using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class TypeParameterChange
    {
        public string ElementId { get; set; }
        public Dictionary<string, string> Values { get; set; }
    }

    public class SetTypeParametersEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        // Language independent aliases for the built-in type text parameters
        private static readonly Dictionary<string, BuiltInParameter> Aliases =
            new Dictionary<string, BuiltInParameter>(StringComparer.OrdinalIgnoreCase)
            {
                { "typeMark", BuiltInParameter.ALL_MODEL_TYPE_MARK },
                { "description", BuiltInParameter.ALL_MODEL_DESCRIPTION },
                { "typeComments", BuiltInParameter.ALL_MODEL_TYPE_COMMENTS },
                { "url", BuiltInParameter.ALL_MODEL_URL },
            };

        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        private List<TypeParameterChange> _changes;

        public object Result { get; private set; }
        public string ErrorMessage { get; private set; }

        public void SetParameters(List<TypeParameterChange> changes)
        {
            _changes = changes;
            Result = null;
            ErrorMessage = null;
            _resetEvent.Reset();
        }

        public bool WaitForCompletion(int timeoutMilliseconds = 10000)
        {
            return _resetEvent.WaitOne(timeoutMilliseconds);
        }

        private static Parameter FindParameter(ElementType type, string name)
        {
            if (Aliases.TryGetValue(name, out var builtIn))
            {
                var p = type.get_Parameter(builtIn);
                if (p != null)
                    return p;
            }

            Parameter found = null;
            foreach (Parameter parameter in type.Parameters)
            {
                if (parameter.Definition.Name != name)
                    continue;
                if (found == null || (found.IsReadOnly && !parameter.IsReadOnly))
                    found = parameter;
            }
            return found;
        }

        private static string Read(Parameter parameter)
        {
            return parameter.StorageType == StorageType.String
                ? parameter.AsString() ?? ""
                : parameter.AsValueString() ?? "";
        }

        public void Execute(UIApplication app)
        {
            try
            {
                var doc = app.ActiveUIDocument.Document;

                // All or nothing: resolve and check everything before the first change
                var plan = new List<(ElementType Type, Parameter Parameter, string Name, string Value)>();
                var seenTypes = new HashSet<int>();
                foreach (var change in _changes)
                {
                    var element = ElementInfoUtils.GetElements(doc, new[] { change.ElementId })[0];
                    // An instance stands for its type
                    var type = element as ElementType
                        ?? doc.GetElement(element.GetTypeId()) as ElementType;
                    if (type == null)
                        throw new ArgumentException($"Element {change.ElementId} has no type");
                    if (!seenTypes.Add(type.Id.GetIntValue()))
                        throw new ArgumentException($"Type {type.Id.GetIntValue()} is listed more than once");

                    foreach (var pair in change.Values)
                    {
                        var parameter = FindParameter(type, pair.Key);
                        if (parameter == null)
                            throw new ArgumentException($"Type '{type.Name}' has no parameter '{pair.Key}'");
                        if (parameter.IsReadOnly)
                            throw new InvalidOperationException($"Parameter '{pair.Key}' of type '{type.Name}' is read only");
                        if (parameter.StorageType == StorageType.ElementId)
                            throw new InvalidOperationException($"Parameter '{pair.Key}' references an element and cannot be set here");
                        plan.Add((type, parameter, pair.Key, pair.Value));
                    }
                }

                var before = plan.Select(x => Read(x.Parameter)).ToList();

                using (var transaction = new Transaction(doc, "Set Type Parameters"))
                {
                    transaction.Start();
                    try
                    {
                        foreach (var item in plan)
                        {
                            bool ok;
                            switch (item.Parameter.StorageType)
                            {
                                case StorageType.String:
                                    ok = item.Parameter.Set(item.Value);
                                    break;
                                case StorageType.Double:
                                case StorageType.Integer:
                                    ok = item.Parameter.SetValueString(item.Value);
                                    break;
                                default:
                                    ok = false;
                                    break;
                            }
                            if (!ok)
                                throw new InvalidOperationException(
                                    $"Revit refused value '{item.Value}' for '{item.Name}' of type '{item.Type.Name}'");
                        }

                        if (transaction.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit rolled back the change");
                    }
                    catch
                    {
                        if (transaction.GetStatus() == TransactionStatus.Started)
                            transaction.RollBack();
                        throw;
                    }
                }

                Result = new
                {
                    changed = plan.Count,
                    parameters = plan.Select((x, i) => new
                    {
                        typeId = x.Type.Id.GetIntValue(),
                        type = x.Type.Name,
                        family = (x.Type as FamilySymbol)?.FamilyName,
                        category = x.Type.Category?.Name,
                        parameter = x.Name,
                        before = before[i],
                        after = Read(x.Parameter)
                    }).ToList()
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
            return "Set type parameters";
        }
    }
}
