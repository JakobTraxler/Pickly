using System.Windows;
using System.Windows.Input;

namespace UltraFastRawCuller.App.Views;

public sealed record DialogResultData(string Text, bool Checked);

public partial class DialogWindow : Window
{
    public DialogWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (InputBox.Visibility == Visibility.Visible)
            {
                InputBox.Focus();
                InputBox.SelectAll();
            }
            else
            {
                OkButton.Focus();
            }
        };
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (InputBox.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(InputBox.Text))
        {
            InputBox.Focus();
            return;
        }
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }
}

/// <summary>Einheitliche Dialoge im Quittly-Stil.</summary>
public static class Dialogs
{
    public static bool Confirm(Window? owner, string title, string message, string okText = "OK",
        bool danger = false, string icon = "info")
    {
        DialogWindow dialog = Create(owner, title, message, okText, danger, icon);
        return dialog.ShowDialog() == true;
    }

    public static DialogResultData? AskText(Window? owner, string title, string message, string label, string defaultText,
        string? checkText, bool checkDefault, string okText, string icon = "folder")
    {
        DialogWindow dialog = Create(owner, title, message, okText, danger: false, icon);
        dialog.InputLabel.Text = label;
        dialog.InputLabel.Visibility = Visibility.Visible;
        dialog.InputBox.Text = defaultText;
        dialog.InputBox.Visibility = Visibility.Visible;
        if (checkText is not null)
        {
            dialog.OptionBox.Content = checkText;
            dialog.OptionBox.IsChecked = checkDefault;
            dialog.OptionBox.Visibility = Visibility.Visible;
        }

        return dialog.ShowDialog() == true
            ? new DialogResultData(dialog.InputBox.Text.Trim(), checkText is null ? checkDefault : dialog.OptionBox.IsChecked == true)
            : null;
    }

    public static void Info(Window? owner, string title, string message)
    {
        DialogWindow dialog = Create(owner, title, message, "OK", danger: false, "info");
        dialog.CancelButton.Visibility = Visibility.Collapsed;
        dialog.ShowDialog();
    }

    private static DialogWindow Create(Window? owner, string title, string message, string okText, bool danger, string icon)
    {
        var dialog = new DialogWindow();
        if (owner is not null && owner.IsVisible)
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.OkButton.Content = okText;
        dialog.HeaderIcon.Kind = icon;
        if (danger)
        {
            dialog.OkButton.Style = (Style)dialog.FindResource("RejectButton");
            dialog.IconTile.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "RejectSoft");
            dialog.HeaderIcon.SetResourceReference(Controls.Icon.ForegroundProperty, "Reject");
        }
        return dialog;
    }
}
