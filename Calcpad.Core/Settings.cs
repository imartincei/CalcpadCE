using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Xml.Serialization;

namespace Calcpad.Core
{
    public enum SettingKey
    {
        Decimals,
        Degrees,
        ReturnAngleUnits,
        Complex,
        Substitute,
        FormatEquations,
        ZeroSmallMatrixElements,
        ShowHiddenOutput,
        MaxOutputCount,
        IsUs,
        VectorGraphics,
        ColorScale,
        SmoothScale,
        Shadows,
        AdaptivePlot,
        PlotWidth,
        PlotHeight,
        PlotStep,
        Precision,
        Tol,
        CalculatePost,
        MacroCalls,
        MathRenderer
    }

    /// <summary>When <c>name$</c> is parsed as a macro call.</summary>
    public enum MacroCallMode
    {
        /// <summary>Once a macro is defined.</summary>
        Auto,
        On,
        Off
    }

    /// <summary>
    /// JSON payload of the <c>#settings {...}</c> directive.
    /// </summary>
    public sealed class SettingsDto : DirectiveDto<SettingsDto, SettingKey>
    {
        public int? Decimals { get; set; }
        public int? Degrees { get; set; }
        public bool? ReturnAngleUnits { get; set; }
        public bool? Complex { get; set; }
        public bool? Substitute { get; set; }
        public bool? FormatEquations { get; set; }
        public bool? ZeroSmallMatrixElements { get; set; }
        public bool? ShowHiddenOutput { get; set; }
        public int? MaxOutputCount { get; set; }
        public bool? IsUs { get; set; }
        public bool? VectorGraphics { get; set; }
        public string ColorScale { get; set; }
        public bool? SmoothScale { get; set; }
        public bool? Shadows { get; set; }
        public bool? AdaptivePlot { get; set; }
        public int? PlotWidth { get; set; }
        public int? PlotHeight { get; set; }
        public int? PlotStep { get; set; }
        public double? Precision { get; set; }
        public double? Tol { get; set; }
        public bool? CalculatePost { get; set; }
        public string MacroCalls { get; set; }

        internal MacroCallMode? ParsedMacroCalls => MacroCalls?.ToLowerInvariant() switch
        {
            "auto" => MacroCallMode.Auto,
            "on" => MacroCallMode.On,
            "off" => MacroCallMode.Off,
            _ => null
        };

        public string MathRenderer { get; set; }

        internal MathRenderers? MathRendererValue => MathRenderer?.ToLowerInvariant() switch
        {
            "html" => MathRenderers.Html,
            "mathml" => MathRenderers.MathMl,
            _ => null
        };

        /// <summary>
        /// Bounds mirror how <c>Calcpad.Core</c> constrains each value: <c>decimals</c> and
        /// <c>maxOutputCount</c> match their setter clamps, <c>precision</c>/<c>tol</c> match the
        /// solver's read clamp, <c>degrees</c> is a hard array index (0..2), and the plot
        /// dimensions only require a positive size (Core imposes no upper bound).
        /// </summary>
        protected override void Validate(List<DirectiveError<SettingKey>> errors)
        {
            CheckRange(errors, SettingKey.Decimals, "decimals", Decimals, 0, 15);
            CheckRange(errors, SettingKey.Degrees, "degrees", Degrees, 0, 2);
            CheckRange(errors, SettingKey.MaxOutputCount, "maxOutputCount", MaxOutputCount, 5, 100);
            CheckRange(errors, SettingKey.PlotWidth, "plotWidth", PlotWidth, 1, null);
            CheckRange(errors, SettingKey.PlotHeight, "plotHeight", PlotHeight, 1, null);
            CheckRange(errors, SettingKey.PlotStep, "plotStep", PlotStep, 0, null);
            CheckRange(errors, SettingKey.Precision, "precision", Precision, 1e-15, 1e-2);
            CheckRange(errors, SettingKey.Tol, "tol", Tol, 1e-15, 1e-2);
            if (ColorScale is not null && !Enum.TryParse<PlotSettings.ColorScales>(ColorScale, true, out _))
                errors.Add(new(SettingKey.ColorScale, $"'colorScale' must be one of: {string.Join(", ", Enum.GetNames(typeof(PlotSettings.ColorScales)))}"));
            if (MacroCalls is not null && ParsedMacroCalls is null)
                errors.Add(new(SettingKey.MacroCalls, "'macroCalls' must be one of: auto, on, off"));
            if (MathRenderer is not null && MathRendererValue is null)
                errors.Add(new(SettingKey.MathRenderer, "'mathRenderer' must be one of: html, mathml"));
        }
    }

    [Serializable()]
    public class Settings
    {
        public MathSettings Math { get; set; } = new();
        public PlotSettings Plot { get; set; } = new();
        public bool IsUs { get; set; } = true;
        // When false, #post blocks are skipped in the input form
        public bool CalculatePost { get; set; } = true;
        public MacroCallMode MacroCalls { get; set; }
    }

    [Serializable()]
    public class MathSettings
    {
        private int _decimals;
        private int _maxOutputCount;
        public int Decimals
        {
            get => _decimals;
            set
            {
                _decimals = value switch
                {
                    <= 0 => 0,
                    >= 15 => 15,
                    _ => value
                };
            }
        }
        public int Degrees { get; set; }
        public bool ReturnAngleUnits { get; set; }
        public bool IsComplex { get; set; }
        public bool Substitute { get; set; }
        public bool FormatEquations { get; set; }
        public bool ZeroSmallMatrixElements { get; set; }
        public bool ShowHiddenOutput { get; set; }
        public int MaxOutputCount
        {
            get => _maxOutputCount;
            set
            {
                _maxOutputCount = value switch
                {
                    <= 5 => 5,
                    >= 100 => 100,
                    _ => value
                };
            }
        }
        public string FormatString { get; set; }
        public double Precision { get; set; }
        public double Tol { get; set; }
        // Per document only, so never persisted or sent by a host
        [XmlIgnore, JsonIgnore]
        public MathRenderers MathRenderer { get; set; }

        public MathSettings()
        {
            Decimals = 2;
            Degrees = 0;
            ReturnAngleUnits = true;
            IsComplex = false;
            Substitute = true;
            FormatEquations = true;
            ZeroSmallMatrixElements = true;
            ShowHiddenOutput = false;
            MaxOutputCount = 20;
            Precision = 1e-14;
            Tol = 1e-6;
        }
    }

    public enum MathRenderers
    {
        Html,
        MathMl
    }

    [Serializable()]
    public class PlotSettings
    {
        private bool _shadows;
        public bool IsAdaptive { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Step { get; set; }
        public double ScreenScaleFactor { get; set; } = 2.0;
        // Obsolete: WPF-only, to be removed later.
        public string ImagePath { get; set; }
        public string ImageUri { get; set; }
        public bool VectorGraphics { get; set; }
        public ColorScales ColorScale { get; set; }
        public bool SmoothScale { get; set; }
        public bool Shadows
        {
            set => _shadows = value;
            get => _shadows && ColorScale != ColorScales.Gray || ColorScale == ColorScales.None;
        }
        public LightDirections LightDirection { get; set; }

        public enum LightDirections
        {
            North,
            NorthEast,
            East,
            SouthEast,
            South,
            SouthWest,
            West,
            NorthWest
        }

        public enum ColorScales
        {
            None,
            Gray,
            Rainbow,
            Terrain,
            VioletToYellow,
            GreenToYellow,
            Blues,
            BlueToYellow,
            BlueToRed,
            PurpleToYellow,
        }

        public PlotSettings()
        {
            IsAdaptive = true;
            Width = 500;
            Height = 300;
            Step = 0;
            ImagePath = string.Empty;
            ImageUri = string.Empty;
            VectorGraphics = false;
            ColorScale = ColorScales.Rainbow;
            SmoothScale = false;
            Shadows = true;
            LightDirection = LightDirections.NorthWest;
        }
    }
}
