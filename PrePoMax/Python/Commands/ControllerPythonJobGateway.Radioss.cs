using APIs.Python;
using CaeGlobals;
using CaeJob;
using CaeModel;
using FileInOut.Output;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace PrePoMax.Python
{
    internal partial class ControllerPythonJobGateway : IPythonRadiossGateway
    {
        private static bool MpiAvailable(string starter) => File.Exists(starter) &&
            File.Exists(AnalysisJob.RadiossEnginePath(starter, true)) && RadiossParallel.FindMpi(starter) != null;

        public Map Solver(string source, string precision, string executable, string mode, int? count)
        {
            bool write = source != null || precision != null || executable != null || mode != null || count != null;
            if (write) _controller.RefuseWhenCommandsBlocked("Change OpenRadioss settings");
            return _controller.Form.InvokeIfRequired(() =>
            {
                var settings = _controller.Settings;
                var solver = settings.Solver;
                if (write)
                {
                    if (source != null) solver.RadiossBundled = source.ToLowerInvariant() switch
                    {
                        "bundled" => true, "external" => false,
                        _ => throw new PythonAPIException("Use source='bundled' or 'external'.")
                    };
                    if (executable != null)
                    {
                        if (source != null && solver.RadiossBundled)
                            throw new PythonAPIException("An executable requires an external solver.");
                        solver.RadiossExe = executable;
                    }
                    if (precision != null)
                    {
                        if (!solver.RadiossBundled) throw new PythonAPIException("External precision follows the Starter executable.");
                        solver.RadiossDoublePrecision = precision.ToUpperInvariant() switch
                        {
                            "SP" => false, "DP" => true, _ => throw new PythonAPIException("Use SP or DP.")
                        };
                    }
                    if (mode != null) solver.RadiossSmp = mode.ToUpperInvariant() switch
                    {
                        "SMP" => true, "MPI" => false, _ => throw new PythonAPIException("Use SMP or MPI.")
                    };
                    if (count.HasValue) solver.RadiossCount = count.Value;
                    if (!File.Exists(solver.RadiossExe)) throw new PythonAPIException("Select a valid Starter executable.");
                    if (!File.Exists(AnalysisJob.RadiossEnginePath(solver.RadiossExe, solver.RadiossPlan.Processes > 1)))
                        throw new PythonAPIException("Matching Engine not found.");
                    if (solver.RadiossPlan.Processes > 1 && !MpiAvailable(solver.RadiossExe))
                        throw new PythonAPIException("MPI launcher or matching Engine not found.");
                    _controller.Settings = settings;
                    var actual = _controller.Settings.Solver;
                    if (actual.RadiossExe != solver.RadiossExe || actual.RadiossBundled != solver.RadiossBundled ||
                        actual.RadiossSmp != solver.RadiossSmp || actual.RadiossCount != solver.RadiossCount)
                        throw new PythonAPIException("OpenRadioss settings were not applied.");
                    solver = actual;
                }
                string starter = solver.RadiossExe;
                int logical = Environment.ProcessorCount;
                int physical = Math.Clamp(RadiossParallel.PhysicalCores(), 1, logical);
                bool mpi = MpiAvailable(starter);
                return new Map {
                    ["source"] = solver.RadiossBundled ? "bundled" : "external",
                    ["precision"] = AnalysisJob.IsSinglePrecisionStarter(starter) ? "SP" : "DP",
                    ["executable"] = starter, ["mode"] = solver.RadiossSmp ? "SMP" : "MPI",
                    ["count"] = solver.RadiossCount, ["physical_cores"] = physical, ["logical_cores"] = logical,
                    ["mpi_available"] = mpi, ["default_plans"] = RadiossParallel.Defaults(physical, logical, mpi)
                };
            });
        }

        public Map Timing(string job, string plans, bool run, string apply)
        {
            if (run || apply != null) _controller.RefuseWhenCommandsBlocked("OpenRadioss benchmark");
            var choices = BenchmarkJob.Choices(_controller);
            var choice = job == null && choices.Length == 1 ? choices[0] :
                choices.FirstOrDefault(j => string.Equals(j.Name, job, StringComparison.OrdinalIgnoreCase));
            if (choice == null) throw new PythonAPIException("Specify an existing OpenRadioss job.");
            var model = _controller.Model;
            var step = BenchmarkJob.CurrentStep(_controller);
            string path = choice.CacheFile(model);
            var timing = RadiossTiming.Load(path);
            int limit = Environment.ProcessorCount;
            if (run)
            {
                bool mpi = MpiAvailable(choice.Starter);
                var requested = RadiossParallel.Parse(plans ?? RadiossParallel.Defaults(
                    Math.Clamp(RadiossParallel.PhysicalCores(), 1, limit), limit, mpi), limit);
                if (requested.Any(p => p.Processes > 1 && (!mpi || p.Threads != 1)))
                    throw new PythonAPIException("Use available SMP or MPI plans only.");
                var dir = Directory.CreateTempSubdirectory("PrePoMaxBench-");
                try
                {
                    RadiossFileWriter.Write(Path.Combine(dir.FullName, "Bench"), model, choice.Options);
                    var runner = new RadiossBenchmark(choice.Starter, dir.FullName);
                    int cycles = Math.Clamp(12000000 / model.Mesh.Elements.Count, 60, 800);
                    var token = Rpc.RpcRunningCall.Current?.Cancellation ?? CancellationToken.None;
                    var samples = requested.Select(p => runner.MeasurePlan(p, step.TimePeriod, step.StepFactor,
                        step.TargetStep, token, cycles)).ToArray();
                    token.ThrowIfCancellationRequested();
                    timing = new RadiossTiming(runner.StableIncrement, step.StepFactor, step.TargetStep, samples);
                    timing.Save(path);
                }
                finally { dir.Delete(true); }
            }
            var rows = timing?.Samples ?? Array.Empty<RadiossSample>();
            if (apply != null)
            {
                var selected = RadiossParallel.Parse(apply, limit);
                if (selected.Length != 1 || !rows.Any(s => s.Plan == selected[0]) || selected[0].Mode == "Hybrid")
                    throw new PythonAPIException("Select one measured SMP or MPI plan.");
                var p = selected[0];
                Solver(null, null, null, p.Mode, Math.Max(p.Processes, p.Threads));
            }
            var plan = _controller.Settings.Solver.RadiossPlan;
            var current = rows.FirstOrDefault(r => r.Plan == plan);
            var measurements = new Map();
            foreach (var row in rows)
            {
                string key = row.Processes == 1 ? row.Threads.ToString() : $"{row.Processes}x{row.Threads}";
                measurements[key] = new Map { ["mode"] = row.Plan.Mode, ["processes"] = row.Processes,
                    ["threads"] = row.Threads, ["cycles"] = row.Cycles, ["increment"] = row.Increment,
                    ["seconds_per_cycle"] = row.SecondsPerCycle, ["startup_seconds"] = row.Startup,
                    ["seconds_per_frame"] = row.SecondsPerFrame, ["estimated_seconds"] = timing.Estimate(step, row) };
            }
            return new Map { ["job"] = choice.Name, ["step"] = step.Name, ["samples"] = measurements,
                ["precision"] = AnalysisJob.IsSinglePrecisionStarter(choice.Starter) ? "SP" : "DP",
                ["estimated_seconds"] = current == null ? null : timing.Estimate(step, current) };
        }

        public void OpenFrames(string file, string job)
        {
            _controller.RefuseWhenCommandsBlocked("Open OpenRadioss results");
            var analysis = job == null ? null : _controller.GetJob(job);
            _controller.Form.OpenRadiossFrames(file, analysis);
        }

        public Map ResultViews(string operation, string name, string file, string suffix, bool? sync)
        {
            if (operation != "list") _controller.RefuseWhenCommandsBlocked("Change result views");
            return _controller.Form.AutomateViews(operation, name, file, suffix, sync);
        }
    }
}
