using System.IO;
using System.Windows;
using System.Windows.Controls;
using YellowEditorX.Core;

namespace YellowEditorX;

/// <summary>
/// The classes of the open database's folder (lang/&lt;언어&gt;/strings.conf and script/&lt;팩&gt;_constant.lua). The pack's own classes
/// (1000~) get their Lua constant and ko name here; official ones (1~999, the WXCore folder) are only shown.
/// Cards keep class names, so a renamed class shows the new name after reloading.
/// </summary>
public partial class ClassManagerWindow : Window
{
    readonly string dbPath;
    readonly IReadOnlyList<Card> cards;
    List<ClassRow> rows = new();
    /// <summary>The official classes (shown, and checked against), unless the open database is the official one.</summary>
    readonly List<ClassRow> official;
    public bool Changed { get; private set; }

    public ClassManagerWindow(string dbPath, IReadOnlyList<Card> cards)
    {
        this.dbPath = dbPath;
        this.cards = cards;
        official = CardDb.OfficialPath is { } o && !string.Equals(Path.GetFullPath(o), Path.GetFullPath(dbPath), StringComparison.OrdinalIgnoreCase)
            ? ClassRows.Read(o) : new();
        InitializeComponent();
        Refresh();
    }

    int Kind => KindRace?.IsChecked == true ? ClassTable.Race : KindLrig?.IsChecked == true ? ClassTable.LrigType : ClassTable.System;

    void Refresh()
    {
        if (Grid == null) return;
        rows = ClassRows.Read(dbPath).Concat(official).ToList();
        string q = (SearchBox?.Text ?? "").Trim().ToLowerInvariant();
        var shown = rows.Where(r => r.Kind == Kind && (OricaOnlyBox.IsChecked != true || r.IsOrica))
                        .Where(r => q.Length == 0 || $"{r.Id} {r.Const} {r.Ja} {r.Ko}".ToLowerInvariant().Contains(q)).ToList();
        Grid.ItemsSource = shown;
        StatusText.Text = $"{shown.Count}개";
    }

    void Kind_Changed(object sender, RoutedEventArgs e) => Refresh();
    void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Grid.SelectedItem is not ClassRow r) return;
        IdBox.Text = r.Id.ToString();
        ConstBox.Text = r.Const;
        JaBox.Text = r.Ja;
        KoBox.Text = r.Ko;
    }

    long NextId() => Math.Max(ClassTable.FirstOricaId, rows.Where(r => r.Kind == Kind).Select(r => r.Id + 1).DefaultIfEmpty(0).Max());

    void NextId_Click(object sender, RoutedEventArgs e)
    {
        IdBox.Text = NextId().ToString();
        ConstBox.Text = JaBox.Text = KoBox.Text = "";
        ConstBox.Focus();
    }

    void SaveEntry_Click(object sender, RoutedEventArgs e)
    {
        long id = NextId();
        if (IdBox.Text.Trim().Length > 0 && !long.TryParse(IdBox.Text.Trim(), out id))
        {
            MessageBox.Show(this, "ID는 숫자로 입력해 주세요.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var row = new ClassRow(Kind, id, ConstBox.Text.Trim().ToUpperInvariant(), JaBox.Text.Trim(), KoBox.Text.Trim());
        var was = rows.FirstOrDefault(r => r.Kind == row.Kind && r.Id == row.Id);
        if (ClassRows.Check(row, rows) is { } err)
        {
            MessageBox.Show(this, err, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (was != null && was.Name != row.Name && ClassRows.Used(cards, was)
            && MessageBox.Show(this, $"「{was.Name}」을(를) 쓰는 카드도 「{row.Name}」으로 바뀌어요. 바꿀까요?", Title,
                               MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        ClassRows.Write(dbPath, row);
        Changed = true;
        Refresh();
        StatusText.Text = $"저장했어요: {row.Id} {row.Name}";
    }

    void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ClassRow r) return;
        if (!r.IsOrica)
        {
            MessageBox.Show(this, "공식 클래스(1~999)는 지울 수 없어요.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (ClassRows.Used(cards, r))
        {
            MessageBox.Show(this, $"「{r.Name}」을(를) 쓰는 카드가 있어서 지울 수 없어요.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"「{r.Name}」({r.Id})을(를) 지울까요?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        ClassRows.Delete(dbPath, r.Kind, r.Id);
        Changed = true;
        Refresh();
        StatusText.Text = $"지웠어요: {r.Id} {r.Name}";
    }
}
