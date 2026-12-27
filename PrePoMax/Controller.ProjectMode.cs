using CaeGlobals;
using CaeJob;
using CaeModel;
using System;
using System.Collections.Generic;
using System.Linq;
using static CaeGlobals.UiText;

namespace PrePoMax
{
    public partial class Controller
    {
        private bool _pmxor;
        internal string ProjectMode => _pmxor ? "PMXOR" : "PMX";
        internal string ProjectExtension => _pmxor ? ProjectFile.Extension : ProjectFile.Standard;

        internal string[] PmxBlockers()
        {
            var reasons = new List<string>();
            // The standard reader cannot deserialize a fork-only command, including a pending redo.
            if (_commands?.Commands?.Any(command => command is Commands.CReloadGeometry) == true)
                reasons.Add(Get("Reload geometry"));
            if (_model?.StepCollection != null)
                foreach (var step in _model.StepCollection.StepsList.OfType<DynamicStep>())
                {
                    if (step.OpenRadioss)
                        reasons.Add($"{Get("Step")} · {step.Name} (OpenRadioss)");
                    else if (step.OutputMode != StepOutputMode.Increments)
                        reasons.Add($"{Get("Step")} · {step.Name} (OpenRadioss {Get("Output mode")})");
                }
            if (_model?.Materials != null)
                foreach (var material in _model.Materials.Values)
                    foreach (var plastic in material.Properties.OfType<Plastic>())
                    {
                        if (plastic.Rtcl) reasons.Add($"{Get("Material")} · {material.Name} (RTCL)");
                        if (plastic.Hardening == PlasticHardening.Combined &&
                            plastic.CombinedHardening != Plastic.DefaultCombinedHardening)
                            reasons.Add($"{Get("Material")} · {material.Name} (C_hard)");
                    }
            if (_jobs != null)
                foreach (var job in _jobs.Values)
                    if (job.FEMSolver == FEMSolverEnum.OpenRadioss)
                        reasons.Add($"{Get("Analysis")} · {job.Name} (OpenRadioss)");
            if (_allResults?.Count > 0) reasons.AddRange(_form.ResultViewBlockers());
            return reasons.ToArray();
        }

        private void SetProjectMode(bool fork)
        {
            _pmxor = fork;
            _form.DisplayProjectMode(fork);
        }

        internal void CheckProjectMode(bool saving = false)
        {
            if (_pmxor || (!saving && _commands?.IsReplayingHistory == true) || PmxBlockers().Length == 0) return;
            SetProjectMode(true);
            _form.WarnProjectMode();
        }

        internal void ChangeProjectMode(string mode)
        {
            RefuseWhenCommandsBlocked("Change project mode");
            bool fork = mode?.ToUpperInvariant() switch
            {
                "PMX" => false, "PMXOR" => true,
                _ => throw new CaeException("Use PMX or PMXOR.")
            };
            if (!fork)
            {
                var reasons = PmxBlockers();
                if (reasons.Length > 0)
                    throw new CaeException(Get("Cannot switch to PMX.") + Environment.NewLine + string.Join(Environment.NewLine, reasons));
            }
            if (fork == _pmxor) return;
            SetProjectMode(fork);
            _modelChanged = true;
        }

        private string ProjectSavePath(string fileName)
        {
            CheckProjectMode(saving: true);
            return ProjectFile.SavePath(fileName, ProjectExtension);
        }
    }
}
