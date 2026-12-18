using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
// EDU: Aliases instead of "using Autodesk.AutoCAD.DatabaseServices;": that namespace and WPF's both have
// classes with the same names, which would make plain names ambiguous. An alias imports just one type.
using Database = Autodesk.AutoCAD.DatabaseServices.Database;
using Document = Autodesk.AutoCAD.ApplicationServices.Document;
using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;
using Transaction = Autodesk.AutoCAD.DatabaseServices.Transaction;

namespace FeatureLineSpotLabels
{
    /// <summary>
    /// The palette's panel. It only reads the drawing. Anything that changes it (selecting labels, Sync)
    /// is sent as a command, see PaletteCommands.
    /// </summary>
    // EDU: "partial" splits one class over several files. The other half is generated from the XAML at
    // build time: it holds InitializeComponent() and a field for every x:Name (CurrentLabelBox, RowList...).
    public partial class SpotPaletteControl : UserControl
    {
        /// <summary>A dropdown entry. The dropdown shows ToString(); the code reads Value and Kind.</summary>
        internal enum ChoiceKind { Placeholder, Keep, Plain, Style, ByLabelStyle, ByMarkerStyle }

        internal sealed record Choice(string Display, string? Value, ChoiceKind Kind)
        {
            public override string ToString() => Display;
        }

        // EDU: An ObservableCollection tells the ListView whenever rows are added or removed, so the list on
        // screen updates by itself. A plain List<T> would need the ListView to be refreshed by hand.
        private readonly ObservableCollection<LabelRow> _rows = new();

        // EDU: Setting a ComboBox's items or selection from code also fires SelectionChanged, as if the user
        // had picked it. This flag lets the handlers ignore those code-made changes.
        private bool _updating;

        /// <summary>The drawing the palette shows. Only one at a time; switching drawings clears the list.</summary>
        internal Document? Document { get; private set; }

        public SpotPaletteControl()
        {
            InitializeComponent();
            RowList.ItemsSource = _rows;
            CurrentStyles.Changed += SelectCurrentStyles;   // keeps the dropdowns in step if the styles change elsewhere
            UpdateCount();
        }

        // ---------------------------------------------------------------- called by SpotPalette and the commands

        /// <summary>Shows a drawing: clears the list and reloads every dropdown from that drawing's styles.</summary>
        internal void BindTo(Document? doc)
        {
            Document = doc;
            _rows.Clear();
            UpdateCount();
            ReloadStyles();
            ResetChangeBoxes();
            DrawingLabel.Text = doc == null ? "No drawing open" : Path.GetFileName(doc.Name);
            SetStatus(doc == null ? "No drawing open." : "Ready.");
        }

        /// <summary>Adds rows, skipping labels already in the list.</summary>
        internal void AddRows(IEnumerable<LabelRow> rows)
        {
            // EDU: A HashSet answers "is this already in here?" in one step, without scanning the whole list.
            var listed = new HashSet<ObjectId>(_rows.Select(r => r.MarkerId));
            int added = 0;
            foreach (LabelRow row in rows)
            {
                if (listed.Add(row.MarkerId))   // Add returns false for a duplicate
                {
                    _rows.Add(row);
                    added++;
                }
            }
            UpdateCount();
            SetStatus($"Added {added} label(s).");
        }

        internal void ClearRows()
        {
            _rows.Clear();
            UpdateCount();
        }

        /// <summary>The listed markers and the two "change to" choices, for FLSPOTPALSYNC.</summary>
        internal (List<ObjectId> MarkerIds, Choice? LabelChange, Choice? MarkerChange) GetPending() =>
            (_rows.Select(r => r.MarkerId).ToList(),
             ChangeLabelBox.SelectedItem as Choice,
             ChangeMarkerBox.SelectedItem as Choice);

        /// <summary>After a sync: empty list, fresh style counts, "change to" back to keep.</summary>
        internal void AfterSync(string message)
        {
            ClearRows();
            ReloadStyles();
            ResetChangeBoxes();
            SetStatus(message);
        }

        internal void SetStatus(string message) => StatusText.Text = message;

        // ---------------------------------------------------------------- reading the drawing

        /// <summary>
        /// Runs a read-only look at the drawing. Errors go to the status line instead of escaping.
        /// </summary>
        // EDU: An exception that escapes a palette's event handler can take AutoCAD down with it (there's
        // no command around it to catch it). Every handler here goes through this method for that reason.
        private void ReadDrawing(string what, Action<Database, Transaction> read)
        {
            if (Document == null)
            {
                SetStatus("No drawing open.");
                return;
            }
            try
            {
                // EDU: The palette is modeless: it runs outside any command, so it locks the drawing itself
                // before touching the database. The lock is released when "using" ends.
                using var docLock = Document.LockDocument();
                // EDU: An OpenCloseTransaction doesn't join AutoCAD's stack of command transactions,
                // so it's the safer kind to start from outside a command.
                using Transaction tr = Document.Database.TransactionManager.StartOpenCloseTransaction();
                read(Document.Database, tr);
                tr.Commit();
            }
            catch (Exception ex)
            {
                SetStatus($"Couldn't {what}: {ex.Message}");
            }
        }

        private void ReloadStyles()
        {
            var labelStyles = new List<string>();
            var markerStyles = new List<string>();
            ReadDrawing("read the styles", (db, tr) =>
            {
                labelStyles = LabelStyleReader.ListSpotElevationStyles(db, tr).Select(s => s.Name).ToList();
                markerStyles = MarkerStyleReader.ListMarkerStyles(db, tr).Select(s => s.Name).ToList();
            });

            _updating = true;
            try
            {
                var plain = new Choice(LabelQuery.PlainName, null, ChoiceKind.Plain);
                var keep = new Choice("<keep>", null, ChoiceKind.Keep);
                List<Choice> labels = labelStyles.Select(n => new Choice(n, n, ChoiceKind.Style)).ToList();
                List<Choice> markers = markerStyles.Select(n => new Choice(n, n, ChoiceKind.Style)).ToList();

                CurrentLabelBox.ItemsSource = new[] { plain }.Concat(labels).ToList();
                CurrentMarkerBox.ItemsSource = markers;
                ChangeLabelBox.ItemsSource = new[] { keep, plain }.Concat(labels).ToList();
                ChangeMarkerBox.ItemsSource = new[] { keep }.Concat(markers).ToList();
            }
            finally
            {
                _updating = false;
            }
            SelectCurrentStyles();
            ReloadByStyleBox();
        }

        /// <summary>Fills "add by style" with the styles existing labels use, with how many use each.</summary>
        private void ReloadByStyleBox()
        {
            var byLabel = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var byMarker = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            ReadDrawing("read the labels", (db, tr) =>
            {
                foreach (ObjectId id in LabelQuery.AllMarkers(db, tr))
                {
                    LabelRow row = LabelQuery.BuildRow(db, tr, id);
                    byLabel[row.LabelStyle] = byLabel.GetValueOrDefault(row.LabelStyle) + 1;
                    byMarker[row.MarkerStyle] = byMarker.GetValueOrDefault(row.MarkerStyle) + 1;
                }
            });

            var items = new List<Choice> { new("<add labels by style>", null, ChoiceKind.Placeholder) };
            items.AddRange(byLabel.OrderBy(p => p.Key)
                .Select(p => new Choice($"Label style: {p.Key} ({p.Value})", p.Key, ChoiceKind.ByLabelStyle)));
            items.AddRange(byMarker.OrderBy(p => p.Key)
                .Select(p => new Choice($"Marker style: {p.Key} ({p.Value})", p.Key, ChoiceKind.ByMarkerStyle)));

            _updating = true;
            try
            {
                ByStyleBox.ItemsSource = items;
                ByStyleBox.SelectedIndex = 0;
            }
            finally
            {
                _updating = false;
            }
        }

        /// <summary>Points the two "new labels" dropdowns at CurrentStyles.</summary>
        private void SelectCurrentStyles()
        {
            _updating = true;
            try
            {
                Select(CurrentLabelBox, c => c.Kind == ChoiceKind.Plain
                    ? CurrentStyles.LabelStyle == null
                    : string.Equals(c.Value, CurrentStyles.LabelStyle, StringComparison.OrdinalIgnoreCase));
                Select(CurrentMarkerBox, c => string.Equals(c.Value, CurrentStyles.MarkerStyle, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                _updating = false;
            }
        }

        private void ResetChangeBoxes()
        {
            _updating = true;
            try
            {
                Select(ChangeLabelBox, c => c.Kind == ChoiceKind.Keep);
                Select(ChangeMarkerBox, c => c.Kind == ChoiceKind.Keep);
            }
            finally
            {
                _updating = false;
            }
        }

        // EDU: Func<Choice, bool> is a method passed as a value: "give me a Choice, I'll say if it matches".
        // The callers above pass lambdas (c => ...) so one helper serves every dropdown.
        private static void Select(ComboBox box, Func<Choice, bool> match)
        {
            // A style name that isn't in this drawing leaves the dropdown blank rather than showing a wrong one.
            box.SelectedItem = (box.ItemsSource as IEnumerable<Choice>)?.FirstOrDefault(match);
        }

        private void UpdateCount() => CountText.Text = $"{_rows.Count} in list";

        // ---------------------------------------------------------------- event handlers

        private void CurrentLabelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating || CurrentLabelBox.SelectedItem is not Choice choice)
                return;
            CurrentStyles.LabelStyle = choice.Kind == ChoiceKind.Plain ? null : choice.Value;
        }

        private void CurrentMarkerBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating || CurrentMarkerBox.SelectedItem is not Choice choice)
                return;
            CurrentStyles.MarkerStyle = choice.Value;
        }

        private void ByStyleBox_DropDownOpened(object? sender, EventArgs e) => ReloadByStyleBox();   // counts may have changed

        private void ByStyleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating || ByStyleBox.SelectedItem is not Choice choice || choice.Kind == ChoiceKind.Placeholder)
                return;

            var rows = new List<LabelRow>();
            ReadDrawing("add labels", (db, tr) =>
            {
                foreach (ObjectId id in LabelQuery.AllMarkers(db, tr))
                {
                    LabelRow row = LabelQuery.BuildRow(db, tr, id);
                    string style = choice.Kind == ChoiceKind.ByLabelStyle ? row.LabelStyle : row.MarkerStyle;
                    if (string.Equals(style, choice.Value, StringComparison.OrdinalIgnoreCase))
                        rows.Add(row);
                }
            });
            AddRows(rows);

            // Back to the placeholder, so picking the same style again fires SelectionChanged again.
            // Done after this handler returns: changing the selection inside its own handler is unreliable.
            // EDU: Dispatcher.BeginInvoke queues a method to run on the UI thread once the current event finishes.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _updating = true;
                ByStyleBox.SelectedIndex = 0;
                _updating = false;
            }));
        }

        private void SelectButton_Click(object sender, RoutedEventArgs e) => SendCommand("FLSPOTPALADD");

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            // ToList first: removing rows while looping over the live selection would change it mid-loop.
            // EDU: Cast<LabelRow>() turns the grid's untyped SelectedItems list into LabelRow items for the loop.
            foreach (LabelRow row in RowList.SelectedItems.Cast<LabelRow>().ToList())
                _rows.Remove(row);
            UpdateCount();
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e) => ClearRows();

        private void SyncButton_Click(object sender, RoutedEventArgs e) => SendCommand("FLSPOTPALSYNC");

        /// <summary>Runs one of PaletteCommands' commands in the palette's drawing.</summary>
        // EDU: SendStringToExecute types the text at the command line, as if the user had. The command then
        // runs with a proper document lock, selection prompts and a single undo step. "\u0003" is Esc
        // (Ctrl+C), twice to cancel whatever command was running; "_" means the English command name.
        private void SendCommand(string command)
        {
            if (Document == null || Document != AcApp.DocumentManager.MdiActiveDocument)
            {
                SetStatus("Switch to the palette's drawing first.");
                return;
            }
            try
            {
                Document.SendStringToExecute($"\u0003\u0003_{command} ", true, false, false);
            }
            catch (Exception ex)
            {
                SetStatus($"Couldn't start {command}: {ex.Message}");
            }
        }
    }
}
