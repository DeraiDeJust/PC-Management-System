using CafeManagement.Application.DTOs;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Interfaces;
using CafeManagement.Server.Hubs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/quotes")]
public class QuotesController : ControllerBase
{
    private readonly IApplicationDbContext _context;
    private readonly IHubContext<CafeManagementHub, ICafeManagementHubClient> _hubContext;
    private readonly ILogger<QuotesController> _logger;

    public QuotesController(
        IApplicationDbContext context,
        IHubContext<CafeManagementHub, ICafeManagementHubClient> hubContext,
        ILogger<QuotesController> logger)
    {
        _context = context;
        _hubContext = hubContext;
        _logger = logger;
    }

    [HttpGet]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult<List<QuoteDto>>> GetAllQuotes(CancellationToken cancellationToken)
    {
        var quotes = await _context.Quotes.AsNoTracking()
            .OrderByDescending(q => q.UpdatedAt)
            .Select(q => ToDto(q))
            .ToListAsync(cancellationToken);

        return Ok(quotes);
    }

    [HttpGet("active")]
    [AllowAnonymous]
    public async Task<ActionResult<List<QuoteDto>>> GetActiveQuotes(CancellationToken cancellationToken)
    {
        var quotes = await _context.Quotes.AsNoTracking()
            .Where(q => q.IsActive)
            .OrderByDescending(q => q.UpdatedAt)
            .Select(q => ToDto(q))
            .ToListAsync(cancellationToken);

        return Ok(quotes);
    }

    [HttpGet("{id:int}")]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult<QuoteDto>> GetQuoteById(int id, CancellationToken cancellationToken)
    {
        var quote = await _context.Quotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
        if (quote == null) return NotFound(new { message = "Quote tidak ditemukan." });

        return Ok(ToDto(quote));
    }

    [HttpPost]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult<QuoteDto>> CreateQuote([FromBody] SaveQuoteRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            return BadRequest(new { message = "Teks quote tidak boleh kosong." });

        var now = DateTime.UtcNow;
        var quote = new Quote
        {
            Text = request.Text.Trim(),
            Author = string.IsNullOrWhiteSpace(request.Author) ? "Anonim" : request.Author.Trim(),
            Category = string.IsNullOrWhiteSpace(request.Category) ? "Umum" : request.Category.Trim(),
            IsActive = request.IsActive,
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.Quotes.Add(quote);
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Quote created: #{Id} by {User}", quote.Id, User?.Identity?.Name);
        return CreatedAtAction(nameof(GetQuoteById), new { id = quote.Id }, ToDto(quote));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult<QuoteDto>> UpdateQuote(int id, [FromBody] SaveQuoteRequest request, CancellationToken cancellationToken)
    {
        var quote = await _context.Quotes.FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
        if (quote == null) return NotFound(new { message = "Quote tidak ditemukan." });

        if (string.IsNullOrWhiteSpace(request.Text))
            return BadRequest(new { message = "Teks quote tidak boleh kosong." });

        quote.Text = request.Text.Trim();
        quote.Author = string.IsNullOrWhiteSpace(request.Author) ? "Anonim" : request.Author.Trim();
        quote.Category = string.IsNullOrWhiteSpace(request.Category) ? "Umum" : request.Category.Trim();
        quote.IsActive = request.IsActive;
        quote.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Quote updated: #{Id} by {User}", quote.Id, User?.Identity?.Name);

        return Ok(ToDto(quote));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<IActionResult> DeleteQuote(int id, CancellationToken cancellationToken)
    {
        var quote = await _context.Quotes.FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
        if (quote == null) return NotFound(new { message = "Quote tidak ditemukan." });

        _context.Quotes.Remove(quote);
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Quote deleted: #{Id} by {User}", id, User?.Identity?.Name);
        return NoContent();
    }

    [HttpPost("{id:int}/toggle")]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult<QuoteDto>> ToggleQuoteStatus(int id, CancellationToken cancellationToken)
    {
        var quote = await _context.Quotes.FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
        if (quote == null) return NotFound(new { message = "Quote tidak ditemukan." });

        quote.IsActive = !quote.IsActive;
        quote.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Quote #{Id} toggled to {Status} by {User}", id, quote.IsActive, User?.Identity?.Name);

        return Ok(ToDto(quote));
    }

    [HttpGet("settings")]
    [AllowAnonymous]
    public async Task<ActionResult<QuoteSettingsDto>> GetSettings(CancellationToken cancellationToken)
    {
        var settings = await GetOrCreateSettingsAsync(cancellationToken);
        return Ok(ToDto(settings));
    }

    [HttpPut("settings")]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult<QuoteSettingsDto>> UpdateSettings([FromBody] SaveQuoteSettingsRequest request, CancellationToken cancellationToken)
    {
        if (request.IntervalMinutes < 1)
            return BadRequest(new { message = "Interval penampilan minimal 1 menit." });

        if (request.DisplayDurationSeconds < 3 || request.DisplayDurationSeconds > 300)
            return BadRequest(new { message = "Durasi penampilan harus antara 3 dan 300 detik." });

        var settings = await GetOrCreateSettingsAsync(cancellationToken);
        settings.IsEnabled = request.IsEnabled;
        settings.IntervalMinutes = request.IntervalMinutes;
        settings.DisplayDurationSeconds = request.DisplayDurationSeconds;
        settings.DisplayMode = string.Equals(request.DisplayMode, "Sequential", StringComparison.OrdinalIgnoreCase) ? "Sequential" : "Random";
        settings.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Quote settings updated: Interval={Interval}m, Duration={Duration}s, Enabled={Enabled}",
            settings.IntervalMinutes, settings.DisplayDurationSeconds, settings.IsEnabled);

        var dto = ToDto(settings);

        // Broadcast updated settings to all connected clients
        try
        {
            await _hubContext.Clients.All.UpdateQuoteSettings(dto);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to broadcast quote settings via SignalR");
        }

        return Ok(dto);
    }

    [HttpPost("broadcast")]
    [Authorize(Roles = "Admin,Operator")]
    public async Task<ActionResult> BroadcastQuote([FromBody] BroadcastQuoteRequest request, CancellationToken cancellationToken)
    {
        QuoteDto targetQuote;

        if (request.QuoteId.HasValue)
        {
            var quote = await _context.Quotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == request.QuoteId.Value, cancellationToken);
            if (quote == null) return NotFound(new { message = "Quote tidak ditemukan." });
            targetQuote = ToDto(quote);
        }
        else if (!string.IsNullOrWhiteSpace(request.CustomText))
        {
            targetQuote = new QuoteDto
            {
                Id = 0,
                Text = request.CustomText.Trim(),
                Author = string.IsNullOrWhiteSpace(request.CustomAuthor) ? "Admin" : request.CustomAuthor.Trim(),
                Category = "Pesan Langsung",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
        }
        else
        {
            var activeQuotes = await _context.Quotes.AsNoTracking()
                .Where(q => q.IsActive)
                .ToListAsync(cancellationToken);

            if (activeQuotes.Count == 0)
                return BadRequest(new { message = "Belum ada quote aktif yang dapat dikirim." });

            var random = new Random();
            var picked = activeQuotes[random.Next(activeQuotes.Count)];
            targetQuote = ToDto(picked);
        }

        var settings = await GetOrCreateSettingsAsync(cancellationToken);
        int duration = request.DisplayDurationSeconds.HasValue && request.DisplayDurationSeconds.Value > 0
            ? request.DisplayDurationSeconds.Value
            : settings.DisplayDurationSeconds;

        try
        {
            await _hubContext.Clients.All.ReceiveQuote(targetQuote, duration);
            _logger.LogInformation("Quote broadcasted to all clients: '{Text}' ({Duration}s)", targetQuote.Text, duration);
            return Ok(new { message = "Quote berhasil disiarkan ke semua komputer klien.", quote = targetQuote, durationSeconds = duration });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to broadcast quote via SignalR");
            return StatusCode(500, new { message = "Gagal mengirim quote via SignalR: " + ex.Message });
        }
    }

    private async Task<QuoteSettings> GetOrCreateSettingsAsync(CancellationToken cancellationToken)
    {
        var settings = await _context.QuoteSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings == null)
        {
            settings = new QuoteSettings
            {
                Id = 1,
                IsEnabled = true,
                IntervalMinutes = 5,
                DisplayDurationSeconds = 15,
                DisplayMode = "Random",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _context.QuoteSettings.Add(settings);
            await _context.SaveChangesAsync(cancellationToken);
        }
        return settings;
    }

    private static QuoteDto ToDto(Quote q) => new()
    {
        Id = q.Id,
        Text = q.Text,
        Author = q.Author,
        Category = q.Category,
        IsActive = q.IsActive,
        CreatedAt = q.CreatedAt,
        UpdatedAt = q.UpdatedAt
    };

    private static QuoteSettingsDto ToDto(QuoteSettings s) => new()
    {
        IsEnabled = s.IsEnabled,
        IntervalMinutes = s.IntervalMinutes,
        DisplayDurationSeconds = s.DisplayDurationSeconds,
        DisplayMode = s.DisplayMode,
        UpdatedAt = s.UpdatedAt
    };
}

