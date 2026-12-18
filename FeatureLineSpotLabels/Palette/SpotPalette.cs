using System;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// Owns the palette window. One for the whole AutoCAD session, created the first time it's opened.
    /// It follows the active drawing: switching drawings clears the list and reloads the styles.
    /// </summary>
    internal static class SpotPalette
    {
        // EDU: A PaletteSet is AutoCAD's dockable window (Tool Palettes and Properties are PaletteSets).
        // The GUID lets AutoCAD remember where it was docked and its size between sessions; keep it fixed.
        private static readonly Guid PaletteId = new("6F3B2A41-8C1D-4E7A-9B52-1D0C7E44A9F3");

        private static PaletteSet? s_set;
        private static SpotPaletteControl? s_control;

        /// <summary>The palette's panel while it's open, otherwise null.</summary>
        public static SpotPaletteControl? Control => s_set != null && s_set.Visible ? s_control : null;

        public static void Show()
        {
            if (s_set == null || s_control == null)
                Create();

            Document? active = AcApp.DocumentManager.MdiActiveDocument;
            if (!s_set!.Visible)
            {
                s_set.Visible = true;
                s_control!.BindTo(active);
            }
            else if (s_control!.Document != active)
            {
                s_control.BindTo(active);
            }
        }

        private static void Create()
        {
            // Locals, not the static fields, inside the lambdas below: the compiler can see these are never null.
            var control = new SpotPaletteControl();
            var set = new PaletteSet("FL Spot Labels", PaletteId)
            {
                Style = PaletteSetStyles.ShowCloseButton | PaletteSetStyles.ShowAutoHideButton
                      | PaletteSetStyles.ShowPropertiesMenu,
                MinimumSize = new System.Drawing.Size(300, 480),
                Size = new System.Drawing.Size(380, 680),
                DockEnabled = DockSides.Left | DockSides.Right,
            };
            // EDU: AddVisual hosts a WPF control. (AddVisual is for WPF; Add is for Windows Forms controls.)
            // "true" resizes the control with the palette, the same as FeatureLink does.
            set.AddVisual("Labels", control, true);

            // Closing the palette clears the list.
            set.StateChanged += (sender, e) =>
            {
                if (e.NewState == StateEventIndex.Hide)
                    control.ClearRows();
            };

            // One drawing at a time: follow the active drawing, and let go of one that closes.
            DocumentCollection documents = AcApp.DocumentManager;
            documents.DocumentActivated += (sender, e) =>
            {
                if (set.Visible && e.Document != null && e.Document != control.Document)
                    control.BindTo(e.Document);
            };
            documents.DocumentToBeDestroyed += (sender, e) =>
            {
                if (e.Document == control.Document)
                    control.BindTo(null);
            };

            s_control = control;
            s_set = set;
        }
    }
}
