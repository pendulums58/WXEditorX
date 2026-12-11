using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using YellowEditorX.Core;

namespace YellowEditorX;

/// <summary>data\formats.json: custom format bits for the chips. A WXCore formats\&lt;id&gt;.lua checks the same bit.</summary>
public partial class FormatManagerWindow : Window
{
    readonly CardLists lists;
    readonly string path;
    public bool Modified { get; private set; }

    public FormatManagerWindow(CardLists lists, string path)
    {
        this.lists = lists;
        this.path = path;
        InitializeComponent();
        Refresh();
    }

    void Refresh()
    {
        Grid.ItemsSource = lists.Formats.ToList();
        StatusText.Text = $"{lists.Formats.Count}개";
    }

    void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Grid.SelectedItem is not FormatDef f) return;
        BitBox.Text = f.Bit.ToString();
        IdBox.Text = f.Id;
        NameBox.Text = f.Name;
    }

    void NextBit_Click(object sender, RoutedEventArgs e)
    {
        long next = lists.NextFormatBit();
        if (next == 0) { Warn("남은 비트가 없어요."); return; }
        BitBox.Text = next.ToString();
        IdBox.Text = NameBox.Text = "";
        IdBox.Focus();
    }

    static bool TryBit(string s, out long bit)
    {
        s = s.Trim();
        return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bit)
            : long.TryParse(s, out bit);
    }

    void Warn(string msg) => MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);

    void SaveEntry_Click(object sender, RoutedEventArgs e)
    {
        long bit = lists.NextFormatBit();
        if (BitBox.Text.Trim().Length > 0 && (!TryBit(BitBox.Text, out bit) || !CardLists.IsFormatBit(bit)))
        {
            Warn("비트는 4, 8, 16…처럼 2의 거듭제곱이에요. (0x4도 돼요)");
            return;
        }
        if (bit == 0) { Warn("남은 비트가 없어요."); return; }
        if (bit == Card.FormatKey || bit == Card.FormatDiva) { Warn("공식 포맷(1 키, 2 디바)은 바꿀 수 없어요."); return; }
        string id = IdBox.Text.Trim(), name = NameBox.Text.Trim();
        if (id.Length == 0 || name.Length == 0) { Warn("ID와 이름을 둘 다 입력해 주세요."); return; }
        if (lists.Formats.Any(f => f.Bit != bit && string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)))
        {
            Warn($"ID 「{id}」는 다른 포맷이 쓰고 있어요.");
            return;
        }
        if (lists.Formats.FirstOrDefault(f => f.Bit == bit) is { } was) { was.Id = id; was.Name = name; }
        else lists.Formats = lists.Formats.Append(new FormatDef { Bit = bit, Id = id, Name = name }).OrderBy(f => f.Bit).ToList();
        Save($"저장했어요: {bit} {name}");
    }

    void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not FormatDef f) return;
        if (f.IsOfficial) { Warn("공식 포맷은 지울 수 없어요."); return; }
        if (MessageBox.Show(this, $"「{f.Name}」({f.Bit})을(를) 지울까요?\n카드에 들어간 비트는 그대로 남아요.", Title,
                            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        lists.Formats.Remove(f);
        Save($"지웠어요: {f.Name}");
    }

    void Save(string done)
    {
        try
        {
            lists.SaveFormats(path);
            Modified = true;
            Refresh();
            StatusText.Text = done;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "저장하지 못했어요.\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
