using System.Windows;
using Shared.Theme;

namespace Norsyn.Instruments.UI.Views;

/// <summary>A themed yes/no question, modal to its owner. <see cref="Ask"/> is the view models' confirm function.</summary>
public partial class ConfirmWindow : Window
{
    private ConfirmWindow(Window owner, string question)
    {
        ThemeManager.Apply(this);
        InitializeComponent();
        Owner = owner;
        Question.Text = question;
    }

    /// <summary>True when the user answers Yes; No, Esc and closing the box are all "no".</summary>
    public static bool Ask(Window owner, string question) => new ConfirmWindow(owner, question).ShowDialog() == true;

    private void OnYes(object sender, RoutedEventArgs e) => DialogResult = true;
}
