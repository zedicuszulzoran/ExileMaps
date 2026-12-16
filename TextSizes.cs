using System;
using ExileCore2.Shared.Attributes;
using ExileCore2.Shared.Nodes;
using Hexa.NET.ImGui;

// Added locally: a text size slider for each part of this plugin, in pixels.
// The plugin's author does not ship this file, so keep it when updating.
namespace TextSizing
{
    [Submenu(CollapsedByDefault = true)]
    public class TextSizeSettings
    {
        internal const float Default = 22f, Min = 10f, Max = 60f;

        public RangeNode<float> MapNames { get; set; } = new(Default, Min, Max);
        public RangeNode<float> Weights { get; set; } = new(Default, Min, Max);
        public RangeNode<float> AtlasModifiers { get; set; } = new(Default, Min, Max);
        public RangeNode<float> HideoutRewards { get; set; } = new(Default, Min, Max);
        public RangeNode<float> NextMapsRoute { get; set; } = new(Default, Min, Max);
        public RangeNode<float> RichAreas { get; set; } = new(Default, Min, Max);
        public RangeNode<float> GoBar { get; set; } = new(Default, Min, Max);
        public RangeNode<float> Waypoints { get; set; } = new(Default, Min, Max);
        public RangeNode<float> TourNumbers { get; set; } = new(Default, Min, Max);
        public RangeNode<float> ExpeditionPanels { get; set; } = new(Default, Min, Max);
        public RangeNode<float> IconTooltips { get; set; } = new(Default, Min, Max);
        public RangeNode<float> BuildMode { get; set; } = new(Default, Min, Max);
        public RangeNode<float> PanelWindow { get; set; } = new(Default, Min, Max);
    }

    internal static class TextSize
    {
        /// <summary>Scale that makes text this many pixels tall, whatever ExileCore2's own font size is.</summary>
        internal static float Scale(RangeNode<float> pixels) => Math.Clamp(pixels.Value, TextSizeSettings.Min, TextSizeSettings.Max) / ImGui.GetStyle().FontSizeBase;

        /// <summary>For text drawn on the game. MeasureText matches until this is disposed.</summary>
        internal static IDisposable Use(ExileCore2.Graphics graphics, RangeNode<float> pixels) => graphics.SetTextScale(Scale(pixels));

        /// <summary>For a whole ImGui window. Start it before ImGui.Begin and end it after ImGui.End.</summary>
        internal static FontScope Window(RangeNode<float> pixels)
        {
            ImGui.PushFont(ImGui.GetFont(), Math.Clamp(pixels.Value, TextSizeSettings.Min, TextSizeSettings.Max));
            return new FontScope();
        }

        internal readonly struct FontScope : IDisposable
        {
            public void Dispose() => ImGui.PopFont();
        }
    }
}
