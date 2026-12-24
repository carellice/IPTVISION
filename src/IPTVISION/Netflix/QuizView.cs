using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IPTVISION.Models;
using IPTVISION.ViewModels;

namespace IPTVISION.Netflix;

/// <summary>"Cosa guardo?" e "Mi sento fortunato", uguali a QuizDialog di PWA/web/src/screens/Dialogs.tsx.</summary>
internal sealed class QuizView : Grid
{
    private readonly MainViewModel _vm;
    private readonly StackPanel _body = new();

    public QuizView(MainViewModel vm)
    {
        _vm = vm;
        Background = Nx.B("#99000000");
        Visibility = Visibility.Collapsed;
        TextElement.SetFontFamily(this, Nx.Inter);
        TextElement.SetForeground(this, Nx.Text);
        TextElement.SetFontSize(this, 16);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        var card = new Border { MaxWidth = 560, Margin = new Thickness(24), Padding = new Thickness(20), CornerRadius = new CornerRadius(18), Background = Nx.Panel, VerticalAlignment = VerticalAlignment.Center, Child = _body };
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;
        MouseLeftButtonDown += (_, e) => { e.Handled = true; vm.CloseQuizCommand.Execute(null); };
        Children.Add(card);
        vm.PropertyChanged += OnVm;
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsQuizOpen) or nameof(MainViewModel.IsTvMode):
                var on = _vm.IsQuizOpen && !_vm.IsTvMode;
                if (on && Visibility != Visibility.Visible) Nx.FadeIn(this, .15);
                Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                Build();
                break;
            case nameof(MainViewModel.QuizStep) or nameof(MainViewModel.QuizQuestion) or nameof(MainViewModel.QuizResults) or nameof(MainViewModel.QuizNote) or nameof(MainViewModel.IsQuizLoading):
                Build();
                break;
        }
    }

    private static Tap Item(string name, Thickness padding, UIElement child, Action click) =>
        new(click, name) { Padding = padding, Margin = new Thickness(4, 0, 4, 6), CornerRadius = new CornerRadius(12), Normal = Nx.Surface, Hover = Nx.SurfaceHover, Child = child };

    private void Build()
    {
        _body.Children.Clear();
        if (!_vm.IsQuizOpen || _vm.IsTvMode) return;
        _body.Children.Add(Nx.T(_vm.QuizTitle, 20, FontWeights.Bold));
        _body.Children.Add(Nx.T(_vm.QuizStep, 13, color: Nx.Text2, margin: new Thickness(0, 0, 0, 14)));
        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        if (_vm.QuizQuestion is { } q)
        {
            _body.Children.Add(Nx.T(q.Text, 17, FontWeights.SemiBold, clamp: 0, margin: new Thickness(0, 0, 0, 10)));
            foreach (var o in q.Options) list.Children.Add(Item(o.Label, new Thickness(14, 12, 14, 12), Nx.T(o.Label, 15), () => _vm.AnswerQuizCommand.Execute(o)));
            _body.Children.Add(new SmoothScroll { MaxHeight = 420, Content = list });
        }
        else if (_vm.IsQuizLoading)
        {
            var text = Nx.T("Cerco qualcosa per te…", color: Nx.Text2);
            text.VerticalAlignment = VerticalAlignment.Center;
            _body.Children.Add(Nx.Row(14, new ContentControl { Style = (Style)Application.Current.FindResource("Spinner") }, text));
        }
        else
        {
            if (_vm.QuizNote is { } note) _body.Children.Add(Nx.T(note, 13, color: Nx.Text2, clamp: 0, margin: new Thickness(0, 0, 0, 8)));
            foreach (var hit in _vm.QuizResults) list.Children.Add(Item(hit.Title, new Thickness(10), Result(hit), () => _vm.QuizOpenResultCommand.Execute(hit)));
            _body.Children.Add(new SmoothScroll { MaxHeight = 400, Content = list });
            var more = Nx.Row(8, Nx.Chip(_vm.QuizMoreLabel, null, true, () => _vm.QuizMoreCommand.Execute(null)), Nx.Chip("Ricomincia", null, false, () => _vm.QuizRestartCommand.Execute(null)));
            more.Margin = new Thickness(0, 12, 0, 0);
            _body.Children.Add(more);
        }
        // La prima risposta (o il primo consiglio) ha già il fuoco.
        Dispatcher.BeginInvoke(() => list.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), DispatcherPriority.Loaded);
    }

    private static DockPanel Result(SearchHit hit)
    {
        var letters = Nx.T(hit.Initials, 12, FontWeights.Bold, Nx.Text2);
        (letters.HorizontalAlignment, letters.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        var art = new Image { Stretch = Stretch.UniformToFill };
        art.SetBinding(Image.SourceProperty, new Binding("Item.Art") { Source = hit });
        var text = Nx.Column(Nx.T(hit.Title, 15, FontWeights.SemiBold, clamp: 2), Nx.T(hit.Subtitle, 12, color: Nx.Text2));
        (text.VerticalAlignment, text.Margin) = (VerticalAlignment.Center, new Thickness(12, 0, 0, 0));
        return new DockPanel { Children = { new Grid { Width = 44, Height = 66, Background = Nx.SurfaceHover, Clip = Nx.Rounded(44, 66, 6), Children = { letters, art } }, text } };
    }
}
