using System.Windows;
using System.Windows.Input;
using YellowEditorX.Core;

namespace YellowEditorX;

/// <summary>What <see cref="PackValidator"/> found. A double click shows the card in the main window.</summary>
public partial class ValidationWindow : Window
{
    readonly Action<long> show;

    public ValidationWindow(string dbTitle, IReadOnlyList<PackIssue> issues, Action<long> show)
    {
        this.show = show;
        InitializeComponent();
        int errors = issues.Count(i => i.Level == IssueLevel.Error);
        SummaryText.Text = issues.Count == 0 ? $"{dbTitle}: 문제가 없어요."
                                             : $"{dbTitle}: 오류 {errors}건, 경고 {issues.Count - errors}건";
        IssueGrid.ItemsSource = issues;
    }

    void IssueGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IssueGrid.SelectedItem is PackIssue { Cid: long cid }) show(cid);
    }
}
