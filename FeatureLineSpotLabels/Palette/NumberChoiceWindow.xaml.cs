using System.Linq;
using System.Windows;

namespace FeatureLineSpotLabels
{
    /// <summary>Asks which number in a label's text is the elevation. Shown by PaletteCommands during Sync.</summary>
    public partial class NumberChoiceWindow : Window
    {
        internal enum Outcome { Replace, Skip, Cancel }

        /// <summary>What was pressed. Closing the window any other way (Esc, the X) counts as Cancel.</summary>
        internal Outcome Result { get; private set; } = Outcome.Cancel;

        /// <summary>Index of the chosen number in the question's list.</summary>
        internal int ChosenIndex => NumberList.SelectedIndex;

        /// <summary>True if the same choice should be used for the rest of this sync.</summary>
        internal bool ApplyToRest => ApplyToRestBox.IsChecked == true;

        internal NumberChoiceWindow(NumberQuestion question)
        {
            InitializeComponent();
            LabelInfo.Text = $"Text {question.Handle} at N {question.Spot.Y:0.00}, E {question.Spot.X:0.00}";
            PlainTextBox.Text = question.PlainText;
            Prompt.Text = $"Which number should become the new elevation, {question.NewElevation}?";
            // EDU: This Select overload also passes each item's position (i), used here to number the list.
            NumberList.ItemsSource = question.Numbers.Select((number, i) => $"{i + 1}.   {number}").ToList();
            NumberList.SelectedIndex = question.Suggested;
            ApplyToRestBox.Content = $"Same choice for every other label with {question.Numbers.Count} numbers in this sync";
        }

        private void ReplaceClicked(object sender, RoutedEventArgs e)
        {
            if (NumberList.SelectedIndex < 0)
                return;   // nothing picked yet
            Result = Outcome.Replace;
            // EDU: Setting DialogResult on a window shown as a dialog closes it.
            DialogResult = true;
        }

        private void SkipClicked(object sender, RoutedEventArgs e)
        {
            Result = Outcome.Skip;
            DialogResult = true;
        }
    }
}
