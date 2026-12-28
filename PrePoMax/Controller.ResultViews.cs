using CaeGlobals;
using CaeMesh;
using CaeResults;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using vtkControl;

namespace PrePoMax
{
    // A view contains presentation data only. File and step identify the shared result.
    internal sealed class ResultView
    {
        public string File, Step, Job, Suffix = "result", Field, Component, Variable;
        public int StepId, Increment;
        public float Time, Factor;
        // The toolbar can display an earlier step without creating another view.
        public int? DisplayStepId;
        public bool Selected, CustomPlastic, Radioss;
        public double[] Point, Normal;
        public bool Lighten, ElementWise, Hatch;
        public int SectionColor;
        public byte[] Spectrum;
        public vtkEdgesVisibility Edges;
        public DeformationScaleFactorTypeEnum Scale;
        public UndeformedModelTypeEnum Overlay;
        public ViewResultsTypeEnum Mode;
        public Dictionary<string, PartDisplay> Parts = new();
        public override string ToString() => Step + "-" + Suffix;
        public bool SameStep(ResultView other) => other?.File == File && other.StepId == StepId;
        public ResultView Copy() => JsonSerializer.Deserialize<ResultView>(
            JsonSerializer.SerializeToUtf8Bytes(this, ResultViewBook.Options), ResultViewBook.Options);
    }

    internal record PartDisplay(bool Visible, int Color, bool Contours);

    internal sealed class ResultViewBook
    {
        internal static readonly JsonSerializerOptions Options = new()
        {
            IncludeFields = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        public bool SyncTime = true;
        public List<ResultView> Views = new();
        public Dictionary<string, Dictionary<string, PartDisplay>> Defaults = new();

        internal void MergeLegacySteps()
        {
            var merged = new List<ResultView>();
            foreach (var file in Views.GroupBy(v => v.File))
            {
                var last = file.MaxBy(v => v.StepId);
                var current = file.Where(last.SameStep).ToList();
                merged.AddRange(current);
                var suffixes = current.Select(v => v.Suffix).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var step in file.Where(v => !last.SameStep(v)).GroupBy(v => v.StepId))
                {
                    // Legacy groups started with an automatic view followed by user copies.
                    foreach (var view in step.Skip(step.First().Suffix == "result" ? 1 : 0))
                    {
                        var suffix = view.Suffix;
                        for (int i = 2; !suffixes.Add(view.Suffix); i++) view.Suffix = suffix + " (" + i + ")";
                        view.DisplayStepId = view.StepId;
                        view.StepId = last.StepId;
                        view.Step = last.Step;
                        view.Selected = false;
                        merged.Add(view);
                    }
                }
            }
            Views = merged;
        }
    }

    public partial class Controller
    {
        internal bool CustomPlasticSpectrum;
        internal void CaptureDisplay(ResultView view)
        {
            view.Mode = ViewResultsType;
            view.Edges = CurrentEdgesVisibility;
            view.Overlay = GetUndeformedModelType();
            view.Spectrum = new PmxObjectSerializer().SerializeToBytes(_settings.GetResultSpectrum(CurrentFieldData));
            view.CustomPlastic = CustomPlasticSpectrum;
            var plane = GetSectionViewPlane();
            view.Point = plane?.Point.Coor;
            view.Normal = plane?.Normal.Coor;
            view.Lighten = _sectionViews.LightenColors;
            view.SectionColor = _sectionViews.SectionColor.ToArgb();
            view.Hatch = _sectionViews.Hatch;
            view.ElementWise = _sectionViews.ElementWise;
        }

        internal void RestoreDisplay(ResultView view, FieldData field)
        {
            CurrentFieldData = field;
            _sectionViews.RemoveCurrentSectionView();
            if (view.Point != null && view.Normal != null)
            {
                _sectionViews.SetCurrentSectionViewPlane(view.Point, view.Normal);
                _sectionViews.LightenColors = view.Lighten;
                _sectionViews.SectionColor = Color.FromArgb(view.SectionColor);
                _sectionViews.Hatch = view.Hatch;
                _sectionViews.ElementWise = view.ElementWise;
            }
            var spectrum = view.Spectrum == null ? new vtkMaxColorSpectrum() :
                (vtkMaxColorSpectrum)new PmxObjectSerializer().DeserializeFromBytes(view.Spectrum, 0, view.Spectrum.Length);
            if (field.Name != view.Field || field.Component != view.Component)
                spectrum.MinMaxType = vtkColorSpectrumMinMaxType.Automatic;
            _settings.RestoreViewSpectrum(spectrum, field);
            CustomPlasticSpectrum = view.CustomPlastic;
            SetUndeformedModelType(view.Overlay);
            CurrentEdgesVisibility = view.Edges;
            _viewResultsType = view.Mode;
        }
    }
}
