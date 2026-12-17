using System;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The label and marker style FLSPOT uses for new labels. Shared by the commands and the palette,
    /// so changing it in one place shows up in the other.
    /// </summary>
    // EDU: A static class holds one copy of its data for the whole AutoCAD session. It lasts until AutoCAD
    // closes and is shared by all open drawings (style names are looked up in whichever drawing is active).
    internal static class CurrentStyles
    {
        private static string? s_labelStyle;
        private static string? s_markerStyle;

        // EDU: An event is a list of methods to call when something happens. The palette adds a method
        // with "+=", and every setter below calls them all with Changed?.Invoke() ("?." skips it if none).
        /// <summary>Raised after either style changes, so the palette can update its dropdowns.</summary>
        public static event Action? Changed;

        /// <summary>Civil 3D spot elevation label style for new labels, or null for the plain format.</summary>
        public static string? LabelStyle
        {
            get => s_labelStyle;
            set
            {
                if (s_labelStyle == value)
                    return;
                s_labelStyle = value;
                Changed?.Invoke();
            }
        }

        /// <summary>Civil 3D marker style for new labels. Required: FLSPOT asks for one if it's null.</summary>
        public static string? MarkerStyle
        {
            get => s_markerStyle;
            set
            {
                if (s_markerStyle == value)
                    return;
                s_markerStyle = value;
                Changed?.Invoke();
            }
        }
    }
}
