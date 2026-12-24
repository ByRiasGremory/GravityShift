using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AntigravityAccountSwitcher.Controls;

public sealed partial class PagePreloader : UserControl
{
    public static readonly DependencyProperty IsLoadingProperty =
        DependencyProperty.Register(
            nameof(IsLoading),
            typeof(bool),
            typeof(PagePreloader),
            new PropertyMetadata(false, OnIsLoadingChanged));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(
            nameof(Title),
            typeof(string),
            typeof(PagePreloader),
            new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(
            nameof(Subtitle),
            typeof(string),
            typeof(PagePreloader),
            new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(
            nameof(IsCompact),
            typeof(bool),
            typeof(PagePreloader),
            new PropertyMetadata(false, OnIsCompactChanged));

    private bool _isLoaded;
    private bool _isHiding;
    private int _hideGeneration;

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public PagePreloader()
    {
        InitializeComponent();
        Loaded += OnControlLoaded;
        Unloaded += OnControlUnloaded;
        ApplyTexts();
        ApplyVisualScale();
    }

    private void OnControlLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        if (IsLoading)
            ShowImmediateOrFade(fadeIn: false);
    }

    private void OnControlUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        SpinStoryboard.Stop();
        FadeInStoryboard.Stop();
        FadeOutStoryboard.Stop();
    }

    private static void OnIsLoadingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PagePreloader loader)
            return;

        var loading = (bool)e.NewValue;
        if (loading)
            loader.ShowImmediateOrFade(fadeIn: loader._isLoaded);
        else
            loader.HideWithFade();
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PagePreloader loader)
            loader.ApplyTexts();
    }

    private static void OnIsCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PagePreloader loader)
            loader.ApplyVisualScale();
    }

    private void ApplyTexts()
    {
        TitleTextBlock.Text = Title ?? string.Empty;
        SubtitleTextBlock.Text = Subtitle ?? string.Empty;
        TitleTextBlock.Visibility = string.IsNullOrWhiteSpace(Title) ? Visibility.Collapsed : Visibility.Visible;
        SubtitleTextBlock.Visibility = string.IsNullOrWhiteSpace(Subtitle) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyVisualScale()
    {
        if (IsCompact)
        {
            CardContainer.Padding = new Thickness(28, 24, 28, 24);
            CardContainer.MinWidth = 240;
            CardContainer.CornerRadius = new CornerRadius(18);
            TitleTextBlock.FontSize = 14.5;
            SubtitleTextBlock.FontSize = 11.5;
        }
        else
        {
            CardContainer.Padding = new Thickness(38, 34, 38, 34);
            CardContainer.MinWidth = 290;
            CardContainer.CornerRadius = new CornerRadius(22);
            TitleTextBlock.FontSize = 16;
            SubtitleTextBlock.FontSize = 12.5;
        }
    }

    private void ShowImmediateOrFade(bool fadeIn)
    {
        _hideGeneration++;
        _isHiding = false;
        FadeOutStoryboard.Stop();
        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        Opacity = 1;

        if (!_isLoaded)
        {
            RootOverlay.Opacity = 1;
            return;
        }

        SpinStoryboard.Begin();

        if (fadeIn)
        {
            RootOverlay.Opacity = 0;
            FadeInStoryboard.Begin();
        }
        else
        {
            RootOverlay.Opacity = 1;
        }
    }

    private void HideWithFade()
    {
        IsHitTestVisible = false;
        var gen = ++_hideGeneration;

        if (!_isLoaded || Visibility != Visibility.Visible)
        {
            ForceCollapse();
            return;
        }

        if (_isHiding)
            return;

        _isHiding = true;
        FadeInStoryboard.Stop();
        FadeOutStoryboard.Begin();

        // Safety fallback: guarantee collapse even if WinUI cancels FadeOutStoryboard.Completed
        _ = Task.Delay(320).ContinueWith(_ =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (gen == _hideGeneration && !IsLoading)
                    ForceCollapse();
            });
        });
    }

    private void OnFadeOutCompleted(object? sender, object e)
    {
        if (!_isHiding || IsLoading)
            return;

        ForceCollapse();
    }

    private void ForceCollapse()
    {
        _isHiding = false;
        FadeInStoryboard.Stop();
        FadeOutStoryboard.Stop();
        SpinStoryboard.Stop();
        RootOverlay.Opacity = 0;
        Opacity = 0;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
    }
}
