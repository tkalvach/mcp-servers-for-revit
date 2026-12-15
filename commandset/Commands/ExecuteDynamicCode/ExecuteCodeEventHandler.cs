using System.IO;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Commands.ExecuteDynamicCode
{
    /// <summary>
    /// External event handler that handles code execution
    /// </summary>
    public class ExecuteCodeEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        public const string TransactionModeAuto = "auto";
        public const string TransactionModeNone = "none";

        // Revit 2020 (.NET Framework 4.8) has no binding redirects for Roslyn's dependencies, so Roslyn asks
        // for e.g. System.Runtime.CompilerServices.Unsafe 4.0.4.1 while the newer file sits next to this assembly.
        // Resolve such requests from this assembly's folder, ignoring the requested version.
        static ExecuteCodeEventHandler()
        {
            var dir = Path.GetDirectoryName(typeof(ExecuteCodeEventHandler).Assembly.Location);
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                try
                {
                    var name = new AssemblyName(args.Name).Name;
                    foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (!loaded.IsDynamic && string.Equals(loaded.GetName().Name, name, StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrEmpty(loaded.Location)
                            && string.Equals(Path.GetDirectoryName(loaded.Location), dir, StringComparison.OrdinalIgnoreCase))
                            return loaded;
                    }
                    var candidate = Path.Combine(dir, name + ".dll");
                    return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
                }
                catch
                {
                    return null;
                }
            };
        }

        // Code execution parameters
        private string _generatedCode;
        private object[] _executionParameters;
        private string _transactionMode = TransactionModeAuto;

        // Execution result information
        public ExecutionResultInfo ResultInfo { get; private set; }

        // State synchronization object
        public bool TaskCompleted { get; private set; }
        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);

        // Set the code and parameters to execute
        public void SetExecutionParameters(string code, object[] parameters = null, string transactionMode = TransactionModeAuto)
        {
            _generatedCode = code;
            _executionParameters = parameters ?? Array.Empty<object>();
            _transactionMode = transactionMode == TransactionModeNone ? TransactionModeNone : TransactionModeAuto;
            TaskCompleted = false;
            _resetEvent.Reset();
        }

        // Wait for execution to complete - implementation of the IWaitableExternalEventHandler interface
        public bool WaitForCompletion(int timeoutMilliseconds = 10000)
        {
            _resetEvent.Reset();
            return _resetEvent.WaitOne(timeoutMilliseconds);
        }

        public void Execute(UIApplication app)
        {
            try
            {
                var doc = app.ActiveUIDocument.Document;
                ResultInfo = new ExecutionResultInfo();

                object result;
                if (_transactionMode == TransactionModeNone)
                {
                    result = CompileAndExecuteCode(
                        code: _generatedCode,
                        doc: doc,
                        parameters: _executionParameters
                    );
                }
                else
                {
                    using (var transaction = new Transaction(doc, "Execute AI code"))
                    {
                        transaction.Start();

                        result = CompileAndExecuteCode(
                            code: _generatedCode,
                            doc: doc,
                            parameters: _executionParameters
                        );

                        transaction.Commit();
                    }
                }

                ResultInfo.Success = true;
                ResultInfo.Result = JsonConvert.SerializeObject(result);
            }
            catch (Exception ex)
            {
                ResultInfo.Success = false;
                ResultInfo.ErrorMessage = $"Execution failed: {DescribeException(ex)}";
            }
            finally
            {
                TaskCompleted = true;
                _resetEvent.Set();
            }
        }

        /// <summary>
        /// Builds a diagnostic message: the full exception chain (including inner exceptions)
        /// and, for load/initialization failures, the versions of the assemblies Roslyn depends on.
        /// </summary>
        private static string DescribeException(Exception ex)
        {
            var sb = new System.Text.StringBuilder();
            for (var e = ex; e != null; e = e.InnerException)
            {
                sb.AppendLine($"{e.GetType().FullName}: {e.Message}");
                if (e is ReflectionTypeLoadException rtle)
                {
                    foreach (var le in rtle.LoaderExceptions ?? Array.Empty<Exception>())
                        sb.AppendLine($"  loader: {le?.Message}");
                }
                if (e is FileLoadException fle && !string.IsNullOrEmpty(fle.FusionLog))
                    sb.AppendLine($"  fusion: {fle.FusionLog}");
            }
            sb.AppendLine(ex.StackTrace);
            sb.AppendLine("Loaded assemblies relevant to Roslyn:");
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()
                         .Where(a => !a.IsDynamic)
                         .OrderBy(a => a.GetName().Name))
            {
                var n = a.GetName();
                if (n.Name.StartsWith("Microsoft.CodeAnalysis") || n.Name.StartsWith("System.Collections.Immutable")
                    || n.Name.StartsWith("System.Reflection.Metadata") || n.Name.StartsWith("System.Memory")
                    || n.Name.StartsWith("System.Buffers") || n.Name.StartsWith("System.Runtime.CompilerServices.Unsafe")
                    || n.Name.StartsWith("System.Numerics.Vectors") || n.Name.StartsWith("System.Text.Encoding.CodePages"))
                {
                    string loc;
                    try { loc = a.Location; } catch { loc = "?"; }
                    sb.AppendLine($"  {n.Name} {n.Version} {loc}");
                }
            }
            return sb.ToString();
        }

        private object CompileAndExecuteCode(string code, Document doc, object[] parameters)
        {
            // Wrap the code to standardize the entry point
            var wrappedCode = $@"
using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System.Collections.Generic;

namespace AIGeneratedCode
{{
    public static class CodeExecutor
    {{
        public static object Execute(Document document, object[] parameters)
        {{
            // User code entry point
            {code}
        }}
    }}
}}";

            var syntaxTree = CSharpSyntaxTree.ParseText(wrappedCode);

            // Add the required assembly references (reference all loaded assemblies)
            // Metadata is read lazily by Roslyn, so force it here and skip assemblies it cannot parse
            // (e.g. native or obfuscated assemblies of other Revit add-ins), which would otherwise fail the whole compilation.
            var references = new List<MetadataReference>();
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic || string.IsNullOrEmpty(a.Location)) continue;
                try
                {
                    var reference = MetadataReference.CreateFromFile(a.Location);
                    reference.GetMetadata();
                    references.Add(reference);
                }
                catch (Exception)
                {
                    // Skip unreadable assembly
                }
            }

            // Compile the code
            CSharpCompilation compilation = null;
            for (var attempt = 0; attempt < 10; attempt++)
            {
                compilation = CSharpCompilation.Create(
                    "AIGeneratedCode",
                    syntaxTrees: new[] { syntaxTree },
                    references: references,
                    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                );

                // CS0009: "Metadata file '...' could not be opened". Some assemblies loaded in Revit pass the lazy
                // checks above but still cannot be read by Roslyn; drop them and try again.
                var unreadable = compilation.GetDiagnostics()
                    .Where(d => d.Id == "CS0009")
                    .Select(d => d.GetMessage())
                    .ToList();
                if (unreadable.Count == 0) break;

                var before = references.Count;
                references.RemoveAll(r => r is PortableExecutableReference per && !string.IsNullOrEmpty(per.FilePath)
                    && unreadable.Any(m => m.Contains(per.FilePath)));
                if (references.Count == before) break;
            }

            using (var ms = new MemoryStream())
            {
                var result = compilation.Emit(ms);

                // Handle the compilation result
                if (!result.Success)
                {
                    var errors = string.Join("\n", result.Diagnostics
                        .Where(d => d.Severity == DiagnosticSeverity.Error)
                        .Select(d => $"Line {d.Location.GetLineSpan().StartLinePosition.Line}: {d.GetMessage()}"));
                    throw new Exception($"Code compilation error:\n{errors}");
                }

                // Invoke the execution method via reflection
                ms.Seek(0, SeekOrigin.Begin);
                var assembly = Assembly.Load(ms.ToArray());
                var executorType = assembly.GetType("AIGeneratedCode.CodeExecutor");
                var executeMethod = executorType.GetMethod("Execute");

                return executeMethod.Invoke(null, new object[] { doc, parameters });
            }
        }

        public string GetName()
        {
            return "Execute AI code";
        }
    }

    // Execution result data structure
    public class ExecutionResultInfo
    {
        [JsonProperty("success")]
        public bool Success { get; set; }

        [JsonProperty("result")]
        public string Result { get; set; }

        [JsonProperty("errorMessage")]
        public string ErrorMessage { get; set; } = string.Empty;
    }
}
