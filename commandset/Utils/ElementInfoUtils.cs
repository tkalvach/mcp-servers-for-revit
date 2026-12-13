using Autodesk.Revit.DB;

namespace RevitMCPCommandSet.Utils
{
    public static class ElementInfoUtils
    {
        public static List<Element> GetElements(Document doc, string[] elementIds)
        {
            var elements = new List<Element>();
            foreach (var idText in elementIds)
            {
                var element = int.TryParse(idText, out var value) ? doc.GetElement(new ElementId(value)) : null;
                if (element == null)
                    throw new ArgumentException($"Element {idText} does not exist");
                elements.Add(element);
            }
            return elements;
        }

        public static object Describe(Element element)
        {
            var instance = element as FamilyInstance;
            return new
            {
                id = element.Id.GetIntValue(),
                name = element.Name,
                category = element.Category?.Name,
                flip = instance == null ? null : new
                {
                    handFlipped = instance.HandFlipped,
                    facingFlipped = instance.FacingFlipped,
                    mirrored = instance.Mirrored,
                    canFlipHand = instance.CanFlipHand,
                    canFlipFacing = instance.CanFlipFacing,
                    handOrientation = Direction(instance.HandOrientation),
                    facingOrientation = Direction(instance.FacingOrientation),
                    fromRoom = instance.FromRoom?.Name,
                    toRoom = instance.ToRoom?.Name
                },
                parameters = Parameters(element),
                typeParameters = element.Document.GetElement(element.GetTypeId()) is Element type
                    ? Parameters(type)
                    : null
            };
        }

        private static object Direction(XYZ vector)
        {
            return new { x = Math.Round(vector.X, 3), y = Math.Round(vector.Y, 3), z = Math.Round(vector.Z, 3) };
        }

        private static List<object> Parameters(Element element)
        {
            var result = new List<object>();
            foreach (Parameter parameter in element.Parameters)
            {
                if (!parameter.HasValue)
                    continue;

                var value = parameter.StorageType == StorageType.String
                    ? parameter.AsString()
                    : parameter.AsValueString();
                if (string.IsNullOrEmpty(value))
                    continue;

                result.Add(new
                {
                    name = parameter.Definition.Name,
                    value,
                    readOnly = parameter.IsReadOnly,
                    shared = parameter.IsShared
                });
            }
            return result;
        }
    }
}
