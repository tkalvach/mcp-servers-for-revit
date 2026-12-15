using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class LevelBaseChange
    {
        public string ElementId { get; set; }
        public string ElevationBase { get; set; }
    }

    public class ProjectLocationRequest
    {
        public bool Confirm { get; set; }
        public double? EastWestMm { get; set; }
        public double? NorthSouthMm { get; set; }
        public double? ElevationMm { get; set; }
        public double? AngleToTrueNorthDeg { get; set; }
        public List<LevelBaseChange> LevelBases { get; } = new List<LevelBaseChange>();

        public bool HasSharedCoordinates =>
            EastWestMm.HasValue || NorthSouthMm.HasValue || ElevationMm.HasValue || AngleToTrueNorthDeg.HasValue;
    }

    /// <summary>
    /// Writes the shared coordinates of the Project Base Point (through the active project location,
    /// so no element moves) and the elevation base of level types. Without confirm it only
    /// returns the planned change.
    /// </summary>
    public class SetProjectLocationEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private const double MmPerFoot = 304.8;
        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        private ProjectLocationRequest _request;

        public object Result { get; private set; }
        public string ErrorMessage { get; private set; }

        public void SetRequest(ProjectLocationRequest request)
        {
            _request = request;
            Result = null;
            ErrorMessage = null;
            _resetEvent.Reset();
        }

        public bool WaitForCompletion(int timeoutMilliseconds = 10000)
        {
            return _resetEvent.WaitOne(timeoutMilliseconds);
        }

        private static double ToFeet(double mm) => mm / MmPerFoot;

        private static object Position(ProjectPosition p)
        {
            return new
            {
                eastWestMm = MetricUnits.Mm(p.EastWest),
                northSouthMm = MetricUnits.Mm(p.NorthSouth),
                elevationMm = MetricUnits.Mm(p.Elevation),
                angleToTrueNorthDeg = Math.Round(p.Angle * 180.0 / Math.PI, 4)
            };
        }

        private static int BaseValue(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "survey point":
                case "surveypoint":
                    return 1;
                case "project base point":
                case "projectbasepoint":
                    return 0;
                default:
                    throw new ArgumentException($"Unknown elevationBase '{text}', use 'Project Base Point' or 'Survey Point'");
            }
        }

        private static string BaseName(int value) => value == 1 ? "Survey Point" : "Project Base Point";

        // What must not move: level elevations above the Project Base Point (Level.Elevation depends on the elevation base) and the Project Base Point.
        // The Survey Point is not listed: it sits at the shared origin, so it follows the shared coordinates.
        private static List<(string Name, double Value)> Fingerprint(Document doc)
        {
            var values = new List<(string, double)>();
            foreach (var level in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Id.GetIntValue()))
                values.Add(($"level '{level.Name}' elevation above Project Base Point", level.ProjectElevation));
            var basePoint = BasePoint.GetProjectBasePoint(doc);
            if (basePoint != null)
            {
                values.Add(("Project Base Point X", basePoint.Position.X));
                values.Add(("Project Base Point Y", basePoint.Position.Y));
                values.Add(("Project Base Point Z", basePoint.Position.Z));
            }
            return values;
        }

        public void Execute(UIApplication app)
        {
            try
            {
                var doc = app.ActiveUIDocument.Document;
                var request = _request;

                // Plan everything first, all or nothing
                var projectBasePoint = BasePoint.GetProjectBasePoint(doc);
                var location = doc.ActiveProjectLocation;
                ProjectPosition oldPosition = null, newPosition = null;
                XYZ origin = null;
                if (request.HasSharedCoordinates)
                {
                    if (projectBasePoint == null || location == null)
                        throw new InvalidOperationException("The document has no Project Base Point or active project location");
                    // The shared coordinates are read and written at the Project Base Point, which stays where it is.
                    // The Survey Point is the shared origin and follows the change.
                    origin = projectBasePoint.Position;
                    oldPosition = location.GetProjectPosition(origin);
                    newPosition = new ProjectPosition(
                        request.EastWestMm.HasValue ? ToFeet(request.EastWestMm.Value) : oldPosition.EastWest,
                        request.NorthSouthMm.HasValue ? ToFeet(request.NorthSouthMm.Value) : oldPosition.NorthSouth,
                        request.ElevationMm.HasValue ? ToFeet(request.ElevationMm.Value) : oldPosition.Elevation,
                        request.AngleToTrueNorthDeg.HasValue ? request.AngleToTrueNorthDeg.Value * Math.PI / 180.0 : oldPosition.Angle);
                }

                var seenTypes = new HashSet<int>();
                var levelPlan = new List<(ElementType Type, Parameter Parameter, int Old, int New)>();
                foreach (var change in request.LevelBases)
                {
                    var element = ElementInfoUtils.GetElements(doc, new[] { change.ElementId })[0];
                    var type = element as ElementType ?? doc.GetElement(element.GetTypeId()) as ElementType;
                    if (type == null || !(element is Level || type is LevelType))
                        throw new ArgumentException($"Element {change.ElementId} is not a level or a level type");
                    if (!seenTypes.Add(type.Id.GetIntValue()))
                        throw new ArgumentException($"Level type {type.Id.GetIntValue()} is listed more than once");
                    var parameter = type.get_Parameter(BuiltInParameter.LEVEL_RELATIVE_BASE_TYPE);
                    if (parameter == null || parameter.IsReadOnly || parameter.StorageType != StorageType.Integer)
                        throw new InvalidOperationException($"Level type '{type.Name}' has no writable elevation base");
                    levelPlan.Add((type, parameter, parameter.AsInteger(), BaseValue(change.ElevationBase)));
                }

                object Describe(bool applied, ProjectPosition shared)
                {
                    return new
                    {
                        applied,
                        document = doc.Title,
                        activeProjectLocation = location?.Name,
                        sharedCoordinates = request.HasSharedCoordinates
                            ? new { before = Position(oldPosition), after = Position(shared) }
                            : null,
                        levelTypes = levelPlan.Select(x => new
                        {
                            typeId = x.Type.Id.GetIntValue(),
                            type = x.Type.Name,
                            before = BaseName(x.Old),
                            after = BaseName(x.New)
                        }).ToList()
                    };
                }

                if (!request.Confirm)
                {
                    var preview = Describe(false, newPosition);
                    Result = new
                    {
                        preview = true,
                        note = "Nothing was changed. Repeat the call with confirm=true to apply it.",
                        plan = preview
                    };
                    return;
                }

                var fingerprintBefore = Fingerprint(doc);

                using (var transaction = new Transaction(doc, "Set project location"))
                {
                    transaction.Start();
                    try
                    {
                        if (request.HasSharedCoordinates)
                            location.SetProjectPosition(origin, newPosition);
                        foreach (var item in levelPlan)
                            item.Parameter.Set(item.New);

                        var fingerprintAfter = Fingerprint(doc);
                        var moved = fingerprintBefore.Zip(fingerprintAfter, (x, y) => (x.Name, x.Value, After: y.Value))
                            .Where(x => Math.Abs(x.Value - x.After) > 1e-9)
                            .Select(x => $"{x.Name}: {MetricUnits.Mm(x.Value)} -> {MetricUnits.Mm(x.After)} mm")
                            .ToList();
                        if (moved.Count > 0 || fingerprintBefore.Count != fingerprintAfter.Count)
                            throw new InvalidOperationException(
                                "The change would move levels or the Project Base Point, it was cancelled: " + string.Join("; ", moved));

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

                var actual = request.HasSharedCoordinates ? location.GetProjectPosition(origin) : null;
                Result = Describe(true, actual);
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
            return "Set project location";
        }
    }
}
