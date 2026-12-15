using Autodesk.Revit.DB;

namespace RevitMCPCommandSet.Utils
{
    /// <summary>
    /// Read-only description of the project location setup: base points, shared coordinates,
    /// project locations, Revit links and level elevation bases. All lengths in millimeters.
    /// </summary>
    public static class ProjectLocationUtils
    {
        public static object Describe(Document doc, bool includeLevels)
        {
            return new
            {
                documentTitle = doc.Title,
                documentPath = doc.PathName,
                projectBasePoint = DescribeBasePoint(BasePoint.GetProjectBasePoint(doc)),
                surveyPoint = DescribeBasePoint(BasePoint.GetSurveyPoint(doc)),
                activeProjectLocation = doc.ActiveProjectLocation?.Name,
                projectLocations = doc.ProjectLocations.Cast<ProjectLocation>().Select(DescribeLocation).ToList(),
                links = DescribeLinks(doc),
                levels = includeLevels ? DescribeLevels(doc) : null
            };
        }

        private static object DescribeBasePoint(BasePoint point)
        {
            if (point == null)
                return null;

            return new
            {
                id = point.Id.GetIntValue(),
                isSurveyPoint = point.IsShared,
                // Position in the internal (project) coordinate system
                internalPosition = Xyz(point.Position),
                // Position in the shared coordinate system of the active project location
                sharedPosition = Xyz(point.SharedPosition),
                eastWest = Param(point, BuiltInParameter.BASEPOINT_EASTWEST_PARAM),
                northSouth = Param(point, BuiltInParameter.BASEPOINT_NORTHSOUTH_PARAM),
                elevation = Param(point, BuiltInParameter.BASEPOINT_ELEVATION_PARAM),
                angleToTrueNorthDeg = point.IsShared ? (double?)null : AngleParam(point),
                pinned = point.Pinned,
                // Includes the clip state of the survey point where Revit exposes it as a parameter
                parameters = ElementInfoUtils.Parameters(point)
            };
        }

        private static object DescribeLocation(ProjectLocation location)
        {
            var position = location.GetProjectPosition(XYZ.Zero);
            return new
            {
                name = location.Name,
                eastWestMm = MetricUnits.Mm(position.EastWest),
                northSouthMm = MetricUnits.Mm(position.NorthSouth),
                elevationMm = MetricUnits.Mm(position.Elevation),
                angleToTrueNorthDeg = Math.Round(position.Angle * 180.0 / Math.PI, 4)
            };
        }

        private static List<object> DescribeLinks(Document doc)
        {
            var result = new List<object>();
            foreach (RevitLinkInstance instance in new FilteredElementCollector(doc)
                         .OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                var type = doc.GetElement(instance.GetTypeId()) as RevitLinkType;
                var transform = instance.GetTotalTransform();
                string path = null;
                if (type != null)
                {
                    try
                    {
                        var reference = ExternalFileUtils.GetExternalFileReference(doc, type.Id);
                        path = ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetAbsolutePath());
                    }
                    catch (Exception)
                    {
                        path = null;
                    }
                }

                var linkedDoc = instance.GetLinkDocument();
                result.Add(new
                {
                    instanceId = instance.Id.GetIntValue(),
                    instanceName = instance.Name,
                    typeId = type?.Id.GetIntValue(),
                    path,
                    status = type?.GetLinkedFileStatus().ToString(),
                    loaded = linkedDoc != null,
                    linkedDocumentTitle = linkedDoc?.Title,
                    linkedActiveLocation = linkedDoc?.ActiveProjectLocation?.Name,
                    originMm = Xyz(transform.Origin),
                    rotationDeg = Math.Round(Math.Atan2(transform.BasisX.Y, transform.BasisX.X) * 180.0 / Math.PI, 4),
                    parameters = ElementInfoUtils.Parameters(instance)
                });
            }
            return result;
        }

        private static List<object> DescribeLevels(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .OrderBy(l => l.Elevation)
                .Select(l => (object)new
                {
                    id = l.Id.GetIntValue(),
                    name = l.Name,
                    elevationMm = MetricUnits.Mm(l.Elevation),
                    projectElevationMm = MetricUnits.Mm(l.ProjectElevation),
                    // Elevation base is a property of the level type: 0 = Project Base Point, 1 = Survey Point
                    elevationBase = ElevationBase(doc, l),
                    levelType = doc.GetElement(l.GetTypeId())?.Name
                })
                .ToList();
        }

        private static string ElevationBase(Document doc, Level level)
        {
            var parameter = doc.GetElement(level.GetTypeId())?.get_Parameter(BuiltInParameter.LEVEL_RELATIVE_BASE_TYPE)
                            ?? level.get_Parameter(BuiltInParameter.LEVEL_RELATIVE_BASE_TYPE);
            if (parameter == null || parameter.StorageType != StorageType.Integer)
                return null;
            return parameter.AsInteger() == 1 ? "Survey Point" : "Project Base Point";
        }

        private static object Xyz(XYZ point)
        {
            return new { xMm = MetricUnits.Mm(point.X), yMm = MetricUnits.Mm(point.Y), zMm = MetricUnits.Mm(point.Z) };
        }

        private static double? Param(Element element, BuiltInParameter id)
        {
            var parameter = element.get_Parameter(id);
            return parameter != null && parameter.StorageType == StorageType.Double
                ? MetricUnits.Mm(parameter.AsDouble())
                : (double?)null;
        }

        private static double? AngleParam(Element element)
        {
            var parameter = element.get_Parameter(BuiltInParameter.BASEPOINT_ANGLETON_PARAM);
            return parameter != null ? Math.Round(parameter.AsDouble() * 180.0 / Math.PI, 4) : (double?)null;
        }
    }
}
