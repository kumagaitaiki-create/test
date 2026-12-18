using System.Windows;
using ManualRecorder.Services;

namespace ManualRecorder.Views;

public sealed partial class RecoveryWindow : Window
{
    public RecoveryCandidate? SelectedCandidate { get; private set; }
    public bool DiscardSelected { get; private set; }

    public RecoveryWindow(IReadOnlyList<RecoveryCandidate> candidates)
    {
        InitializeComponent();
        CandidateList.ItemsSource = candidates;
        CandidateList.DisplayMemberPath = "DisplayText";
        CandidateList.SelectedIndex = candidates.Count > 0 ? 0 : -1;
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        SelectedCandidate = CandidateList.SelectedItem as RecoveryCandidate;
        DialogResult = SelectedCandidate != null;
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        SelectedCandidate = CandidateList.SelectedItem as RecoveryCandidate;
        DiscardSelected = SelectedCandidate != null;
        DialogResult = DiscardSelected;
    }
}
