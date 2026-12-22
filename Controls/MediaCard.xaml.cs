using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using WidgetDesk.Services;
using Windows.Storage.Streams;

namespace WidgetDesk.Controls;

public sealed partial class MediaCard : UserControl
{
    private string _artKey = string.Empty;

    public MediaCard()
    {
        InitializeComponent();
    }

    public event EventHandler? PlayPauseRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? PreviousRequested;

    public void Clear()
    {
        TitleText.Text = "Nothing playing";
        ArtistText.Text = "Start playback in any app";
        SourceText.Text = string.Empty;
        Progress.Value = 0;
        PlayGlyph.Glyph = "\uE768";
        Art.Source = null;
        Art.Visibility = Visibility.Collapsed;
        ArtPlaceholder.Visibility = Visibility.Visible;
        _artKey = string.Empty;
    }

    public async Task ApplyAsync(MediaSnapshot snapshot)
    {
        TitleText.Text = snapshot.Title;
        ArtistText.Text = string.IsNullOrWhiteSpace(snapshot.Album)
            ? snapshot.Artist
            : $"{snapshot.Artist} · {snapshot.Album}";
        SourceText.Text = snapshot.SourceApp.ToUpperInvariant();
        Progress.Value = snapshot.Progress * 100;
        PlayGlyph.Glyph = snapshot.IsPlaying ? "\uE769" : "\uE768";

        if (snapshot.ArtKey != _artKey)
        {
            _artKey = snapshot.ArtKey;
            await LoadArtAsync(snapshot.Artwork);
        }
    }

    private async Task LoadArtAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null)
        {
            Art.Source = null;
            Art.Visibility = Visibility.Collapsed;
            ArtPlaceholder.Visibility = Visibility.Visible;
            return;
        }

        try
        {
            using var stream = await reference.OpenReadAsync();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            Art.Source = bitmap;
            Art.Visibility = Visibility.Visible;
            ArtPlaceholder.Visibility = Visibility.Collapsed;
        }
        catch
        {
            Art.Source = null;
            Art.Visibility = Visibility.Collapsed;
            ArtPlaceholder.Visibility = Visibility.Visible;
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => PlayPauseRequested?.Invoke(this, EventArgs.Empty);

    private void Next_Click(object sender, RoutedEventArgs e) => NextRequested?.Invoke(this, EventArgs.Empty);

    private void Previous_Click(object sender, RoutedEventArgs e) => PreviousRequested?.Invoke(this, EventArgs.Empty);
}
