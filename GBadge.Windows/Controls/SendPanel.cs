namespace GBadge.Windows.Controls;

/// <summary>
/// The progress of a send, shown while it runs. Cancel is there until the first packet has gone out: from then
/// on the send runs to its end, because half a send leaves the badge half written.
/// </summary>
public sealed partial class SendPanel : StackPanel
{
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Style = Ui.Style("SecondaryCaptionStyle") };
    private readonly Button _cancel = new() { Content = Loc.Get("Cancel") };
    private readonly ProgressBar _bar = new() { Maximum = 1 };
    private CancellationTokenSource? _stop;

    public SendPanel()
    {
        Spacing = 8;
        Visibility = Visibility.Collapsed;

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_cancel, 1);
        row.Children.Add(_status);
        row.Children.Add(_cancel);
        Children.Add(row);
        Children.Add(_bar);

        _cancel.Click += (_, _) =>
        {
            _cancel.IsEnabled = false;
            _stop?.Cancel();
        };
    }

    /// <summary>Shows the panel while <paramref name="send"/> runs; its exceptions are the caller's.</summary>
    /// <param name="duration">How long it takes, when that is known.</param>
    /// <param name="send">The send, with where it reports its progress and what cancels it.</param>
    public async Task RunAsync(TimeSpan? duration, Func<IProgress<double>, CancellationToken, Task> send)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop;
        _status.Text = duration is { } known
            ? Loc.GetFormat("SendingAbout", Math.Max(1, (int)Math.Round(known.TotalSeconds)))
            : Loc.Get("Sending");
        _bar.Value = 0;
        _cancel.IsEnabled = true;
        _cancel.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
        try
        {
            await send(new Progress<double>(done =>
            {
                _cancel.Visibility = Visibility.Collapsed;
                _bar.Value = done;
            }), stop.Token);
        }
        finally
        {
            _stop = null;
            Visibility = Visibility.Collapsed;
        }
    }
}
