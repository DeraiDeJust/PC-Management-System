using CafeManagement.Application.DTOs;

namespace CafeManagement.Client.Services.Interfaces;

public interface IQuoteDisplayService
{
    QuoteDto? CurrentQuote { get; }
    bool IsQuoteVisible { get; }
    QuoteSettingsDto Settings { get; }
    int DisplayDurationSeconds { get; }

    event Action<QuoteDto, int>? QuoteDisplayed;
    event Action? QuoteDismissed;

    void ShowNextQuote();
    void ShowQuote(QuoteDto quote, int durationSeconds);
    void DismissQuote();
    Task InitializeAsync();
    Task RefreshQuotesAsync();
    Task RefreshSettingsAsync();
}

