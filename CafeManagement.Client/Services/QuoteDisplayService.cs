using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CafeManagement.Application.DTOs;
using CafeManagement.Client.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CafeManagement.Client.Services;

public class QuoteDisplayService : IQuoteDisplayService, IDisposable
{
    private readonly ILogger<QuoteDisplayService> _logger;
    private readonly IConfiguration _configuration;
    private readonly ISignalRService _signalRService;
    private readonly HttpClient _httpClient;

    private List<QuoteDto> _quotesPool = new()
    {
        new QuoteDto { Id = 1, Text = "Istirahatkan mata Anda sejenak setelah menatap layar komputer.", Author = "Tips Kesehatan", Category = "Kesehatan", IsActive = true },
        new QuoteDto { Id = 2, Text = "Pastikan posisi duduk tegak dan rileks demi kesehatan tulang belakang Anda.", Author = "Tips Ergonomi", Category = "Kesehatan", IsActive = true },
        new QuoteDto { Id = 3, Text = "Jangan lupa minum air putih untuk menjaga konsentrasi belajar dan bekerja.", Author = "Tips Kesehatan", Category = "Kesehatan", IsActive = true },
        new QuoteDto { Id = 4, Text = "Gunakan fasilitas komputer dan internet dengan bijak untuk hal-hal yang bermanfaat.", Author = "Layanan Perpustakaan", Category = "Inspirasi", IsActive = true },
        new QuoteDto { Id = 5, Text = "Belajar dan membaca adalah investasi terbaik untuk masa depan Anda.", Author = "Kutipan Inspirasi", Category = "Inspirasi", IsActive = true }
    };
    private int _sequentialIndex = 0;
    private readonly Random _random = new();

    private DispatcherTimer? _intervalTimer;
    private DispatcherTimer? _autoHideTimer;

    public QuoteDto? CurrentQuote { get; private set; }
    public bool IsQuoteVisible { get; private set; }
    public QuoteSettingsDto Settings { get; private set; } = new();
    public int DisplayDurationSeconds { get; private set; } = 15;

    public event Action<QuoteDto, int>? QuoteDisplayed;
    public event Action? QuoteDismissed;

    public QuoteDisplayService(
        ILogger<QuoteDisplayService> logger,
        IConfiguration configuration,
        ISignalRService signalRService,
        HttpClient httpClient)
    {
        _logger = logger;
        _configuration = configuration;
        _signalRService = signalRService;
        _httpClient = httpClient;

        // Pre-select an initial quote immediately so it is available from the first render
        if (_quotesPool.Count > 0)
        {
            CurrentQuote = _quotesPool[_random.Next(_quotesPool.Count)];
        }

        _signalRService.QuoteReceived += (quote, duration) =>
        {
            _logger.LogInformation("SignalR quote received: {Text}", quote.Text);
            ShowQuote(quote, duration);
        };

        _signalRService.QuoteSettingsUpdated += settings =>
        {
            _logger.LogInformation("SignalR quote settings updated: Interval={Interval}m, Duration={Duration}s",
                settings.IntervalMinutes, settings.DisplayDurationSeconds);
            ApplyNewSettings(settings);
        };

        _signalRService.ConnectionStatusChanged += async (s, e) =>
        {
            if (e.IsConnected)
            {
                try
                {
                    _logger.LogInformation("SignalR connected, synchronizing quote settings and active pool");
                    await RefreshSettingsAsync();
                    await RefreshQuotesAsync();
                    if (CurrentQuote == null && Settings.IsEnabled)
                    {
                        System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                        {
                            ShowNextQuote();
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to refresh quotes after SignalR connection");
                }
            }
        };
    }

    public async Task InitializeAsync()
    {
        try
        {
            await RefreshSettingsAsync();
            await RefreshQuotesAsync();

            System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
            {
                SetupTimers();
                if (Settings.IsEnabled)
                {
                    ShowNextQuote();
                }
            });

            _logger.LogInformation("QuoteDisplayService initialized. {Count} active quotes loaded. Interval: {Interval}m",
                _quotesPool.Count, Settings.IntervalMinutes);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize QuoteDisplayService; applying defaults");
            System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
            {
                SetupTimers();
                if (Settings.IsEnabled)
                {
                    ShowNextQuote();
                }
            });
        }
    }

    public async Task RefreshSettingsAsync()
    {
        try
        {
            var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? "http://localhost:5000";
            var response = await _httpClient.GetFromJsonAsync<QuoteSettingsDto>($"{serverUrl}/api/quotes/settings");
            if (response != null)
            {
                ApplyNewSettings(response);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fetch quote settings from server, using defaults");
        }
    }

    public async Task RefreshQuotesAsync()
    {
        try
        {
            var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? "http://localhost:5000";
            var response = await _httpClient.GetFromJsonAsync<List<QuoteDto>>($"{serverUrl}/api/quotes/active");
            if (response != null && response.Count > 0)
            {
                _quotesPool = response;
                _logger.LogInformation("Fetched {Count} active quotes from server", _quotesPool.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fetch active quotes from server, keeping fallback pool");
        }
    }

    private void SetupTimers()
    {
        _intervalTimer?.Stop();
        _intervalTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(Math.Max(1, Settings.IntervalMinutes))
        };
        _intervalTimer.Tick += (s, e) => ShowNextQuote();

        if (Settings.IsEnabled)
        {
            _intervalTimer.Start();
        }

        _autoHideTimer?.Stop();
        _autoHideTimer = new DispatcherTimer();
        _autoHideTimer.Tick += (s, e) =>
        {
            _autoHideTimer.Stop();
            DismissQuote();
        };
    }

    private void ApplyNewSettings(QuoteSettingsDto settings)
    {
        Settings = settings;
        DisplayDurationSeconds = settings.DisplayDurationSeconds;

        System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
        {
            if (_intervalTimer != null)
            {
                _intervalTimer.Interval = TimeSpan.FromMinutes(Math.Max(1, settings.IntervalMinutes));
                if (settings.IsEnabled)
                {
                    if (!_intervalTimer.IsEnabled) _intervalTimer.Start();
                    if (CurrentQuote == null)
                    {
                        ShowNextQuote();
                    }
                }
                else
                {
                    _intervalTimer.Stop();
                    DismissQuote();
                }
            }
            else if (!settings.IsEnabled)
            {
                DismissQuote();
            }
        });
    }

    public void ShowNextQuote()
    {
        if (!Settings.IsEnabled || _quotesPool.Count == 0) return;

        QuoteDto quote;
        if (string.Equals(Settings.DisplayMode, "Sequential", StringComparison.OrdinalIgnoreCase))
        {
            quote = _quotesPool[_sequentialIndex % _quotesPool.Count];
            _sequentialIndex = (_sequentialIndex + 1) % _quotesPool.Count;
        }
        else
        {
            quote = _quotesPool[_random.Next(_quotesPool.Count)];
        }

        ShowQuote(quote, Settings.DisplayDurationSeconds);
    }

    public void ShowQuote(QuoteDto quote, int durationSeconds)
    {
        if (quote == null || string.IsNullOrWhiteSpace(quote.Text)) return;

        var action = () =>
        {
            CurrentQuote = quote;
            IsQuoteVisible = true;
            DisplayDurationSeconds = durationSeconds > 0 ? durationSeconds : Settings.DisplayDurationSeconds;

            QuoteDisplayed?.Invoke(quote, DisplayDurationSeconds);

            if (_autoHideTimer != null)
            {
                _autoHideTimer.Stop();
                _autoHideTimer.Interval = TimeSpan.FromSeconds(DisplayDurationSeconds);
                _autoHideTimer.Start();
            }
        };

        if (System.Windows.Application.Current?.Dispatcher != null && !System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.Invoke(action);
        }
        else
        {
            action();
        }
    }

    public void DismissQuote()
    {
        var action = () =>
        {
            _autoHideTimer?.Stop();
            IsQuoteVisible = false;
            QuoteDismissed?.Invoke();
        };

        if (System.Windows.Application.Current?.Dispatcher != null && !System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.Invoke(action);
        }
        else
        {
            action();
        }
    }

    public void Dispose()
    {
        _intervalTimer?.Stop();
        _autoHideTimer?.Stop();
    }
}

