using Map = System.Collections.Generic.Dictionary<string, object>;

namespace APIs.Python
{
    public interface IPythonRadiossGateway
    {
        Map Solver(string source, string precision, string executable, string mode, int? count);
        Map Timing(string job, string plans, bool run, string apply);
        Map ResultViews(string operation, string name, string file, string suffix, bool? sync);
        void OpenFrames(string file, string job);
    }

    public class RadiossAPI : BaseAPI
    {
        private readonly IPythonJobGateway _jobs;
        internal RadiossAPI(IPythonJobGateway jobs) => _jobs = jobs;
        private IPythonRadiossGateway Gateway => _jobs as IPythonRadiossGateway ??
            throw new PythonAPIException("OpenRadioss requires an application session.");

        [PythonAPI("Read solver defaults, active executable, precision, MPI/SMP count and CPU limits.", Returns = "dict")]
        public Map settings => Gateway.Solver(null, null, null, null, null);

        [PythonAPI("Set application defaults. source is bundled or external. precision is SP or DP for bundled only. " +
                   "An executable selects external. count means MPI processes or SMP threads.",
                   Arguments = "source: str = None, precision: str = None, executable: str = None, mode: str = None, count: int = None",
                   Returns = "dict", Example = "pmx.radioss.configure(source='bundled', precision='SP', mode='MPI', count=4)")]
        public Map configure(object source = null, object precision = null, object executable = null, object mode = null, object count = null)
        {
            JobService.EnsureNoAnalysisRunning(_jobs, "Changing solver settings");
            return Gateway.Solver(PythonValueConverter.ToText(source, "source", true),
                PythonValueConverter.ToText(precision, "precision", true), PythonValueConverter.ToText(executable, "executable", true),
                PythonValueConverter.ToText(mode, "mode", true), count == null ? null : PythonValueConverter.ToInt(count, "count"));
        }

        private Map Timing(object job, string plans, bool run, string apply)
        {
            if (run || apply != null) JobService.EnsureNoAnalysisRunning(_jobs, "Benchmark");
            return Gateway.Timing(PythonValueConverter.ToText(job, "job", true), plans, run, apply);
        }

        [PythonAPI("Measure the active OpenRadioss step. Comma-separated SMP counts or MPI Nx1. " +
                   "Omit plans for CPU defaults. Saves measurements without changing settings.",
                   Arguments = "job: str = None, plans: str = None", Returns = "dict",
                   Example = "pmx.radioss.benchmark('Shear', plans='1,2,2x1')")]
        public Map benchmark(object job = null, object plans = null) =>
            Timing(job, PythonValueConverter.ToText(plans, "plans", true), true, null);

        [PythonAPI("Cached measurements and estimated_seconds for the current plan, None if unmeasured.",
                   Arguments = "job: str = None", Returns = "dict")]
        public Map estimate(object job = null) => Timing(job, null, false, null);

        [PythonAPI("Apply one measured SMP or MPI plan globally, e.g. '4' or '4x1'.",
                   Arguments = "plan: str, job: str = None", Returns = "dict")]
        public Map apply_benchmark(object plan, object job = null) =>
            Timing(job, null, false, PythonValueConverter.ToText(plan, "plan", false));
    }

    public class ResultViewsAPI : BaseAPI
    {
        private readonly IPythonJobGateway _jobs;
        internal ResultViewsAPI(IPythonJobGateway jobs) => _jobs = jobs;
        private Map Call(string operation, object name = null, object file = null, object suffix = null, bool? sync = null)
        {
            if (_jobs is not IPythonRadiossGateway gateway) throw new PythonAPIException("No result view session.");
            return gateway.ResultViews(operation, PythonValueConverter.ToText(name, "name", true),
                PythonValueConverter.ToText(file, "file", true), PythonValueConverter.ToText(suffix, "suffix", true), sync);
        }

        [PythonAPI("List views, active name and time synchronization. File disambiguates repeated names.", Returns = "dict")]
        public Map list() => Call("list");
        [PythonAPI("Select a view by full name.", Arguments = "name: str, file: str = None", Returns = "dict")]
        public Map select(object name, object file = null) => Call("select", name, file);
        [PythonAPI("Duplicate the current view and select the copy.", Arguments = "suffix: str = None", Returns = "dict")]
        public Map duplicate(object suffix = null) => Call("duplicate", suffix: suffix);
        [PythonAPI("Rename only the suffix of the selected view.", Arguments = "suffix: str", Returns = "dict")]
        public Map rename(object suffix) => Call("rename", suffix: suffix);
        [PythonAPI("Delete the current view. Each step must retain one view.", Returns = "dict")]
        public Map delete() => Call("delete");
        [PythonAPI("Synchronize time between views of the same step.", Arguments = "enabled: bool", Returns = "dict")]
        public Map synchronize_time(object enabled) => Call("sync", sync: PythonValueConverter.ToBool(enabled, "enabled"));
    }
}
