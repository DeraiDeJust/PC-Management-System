using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using CafeManagement.Application.DTOs;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Interfaces;
using CafeManagement.Core.Enums;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System.Globalization;
using System.Reflection;

namespace CafeManagement.Application.Services;

public interface IReportService
{
    Task<SystemOverviewDto> GetSystemOverviewAsync();
    Task<UserUsageReportDto> GetUserUsageReportAsync(int userId, DateTime startDate, DateTime endDate);
    Task<List<UserUsageReportDto>> GetAllUsersUsageReportAsync(DateTime startDate, DateTime endDate);
    Task<ClientUsageReportDto> GetClientUsageReportAsync(int clientId, DateTime startDate, DateTime endDate);
    Task<List<ClientUsageReportDto>> GetAllClientsUsageReportAsync(DateTime startDate, DateTime endDate);
    Task<List<UserComputerUsageReportDto>> GetUserComputerUsageReportAsync(DateTime startUtc, DateTime endUtcExclusive);
    Task<ExportReportDto> ExportSystemOverviewReportAsync(string format = "PDF");
    Task<ExportReportDto> ExportUserUsageReportAsync(DateTime startDate, DateTime endDate, string format = "PDF");
    Task<ExportReportDto> ExportClientUsageReportAsync(DateTime startDate, DateTime endDate, string format = "PDF");
    Task<ExportReportDto> ExportUserComputerUsageReportAsync(DateTime startDate, DateTime endDate, string format = "PDF");
    Task<byte[]> GeneratePdfReportAsync<T>(IEnumerable<T> data, string reportType) where T : class;
    Task<byte[]> GenerateExcelReportAsync<T>(IEnumerable<T> data, string reportType) where T : class;
}

public class ReportService : IReportService
{
    private readonly IApplicationDbContext _context;
    private readonly ILogger<ReportService> _logger;

    public ReportService(IApplicationDbContext context, ILogger<ReportService> logger)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<SystemOverviewDto> GetSystemOverviewAsync()
    {
        try
        {
            var users = await _context.Users.ToListAsync();
            var clients = await _context.Clients.ToListAsync();
            var sessions = await _context.Sessions.ToListAsync();

            var activeUsers = users.Count(u => u.IsActive);
            var activeClients = clients.Count(c => c.Status == ClientStatus.Online);
            var activeSessions = sessions.Count(s => s.Status == SessionStatus.Active);

            // Average session duration (for completed sessions)
            var completedSessions = sessions.Where(s => s.EndTime.HasValue).ToList();
            var averageSessionDuration = completedSessions.Any()
                ? completedSessions.Average(s => (s.EndTime!.Value - s.StartTime).TotalMinutes)
                : 0;

            // Client status distribution
            var clientStatusGroups = clients
                .GroupBy(c => c.Status)
                .Select(g => new ClientStatusCountDto
                {
                    Status = g.Key.ToString(),
                    Count = g.Count(),
                    Percentage = clients.Any() ? (decimal)g.Count() / clients.Count() * 100 : 0
                })
                .ToList();

            // Profession distribution
            var professionGroups = users
                .GroupBy(u => string.IsNullOrWhiteSpace(u.Profession) ? "Belum Diisi" : u.Profession.Trim())
                .Select(g => new ProfessionCountDto
                {
                    Profession = g.Key,
                    Count = g.Count(),
                    Percentage = users.Any() ? Math.Round((decimal)g.Count() / users.Count * 100, 1) : 0
                })
                .OrderByDescending(g => g.Count)
                .ToList();

            // Peak utilization calculation (simplified - based on active vs total clients)
            var peakUtilizationPercentage = activeClients > 0
                ? (decimal)activeSessions / activeClients * 100
                : 0;

            return new SystemOverviewDto
            {
                TotalUsers = users.Count,
                ActiveUsers = activeUsers,
                TotalClients = clients.Count,
                ActiveClients = activeClients,
                ActiveSessions = activeSessions,
                AverageSessionDuration = (decimal)averageSessionDuration,
                PeakUtilizationPercentage = Math.Round(peakUtilizationPercentage, 2),
                ClientStatusDistribution = clientStatusGroups,
                ProfessionDistribution = professionGroups
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating system overview");
            throw;
        }
    }

    public async Task<UserUsageReportDto> GetUserUsageReportAsync(int userId, DateTime startDate, DateTime endDate)
    {
        try
        {
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Id == userId)
                ?? throw new ArgumentException($"User with ID {userId} not found");

            var sessions = await _context.Sessions
                .Include(s => s.Client)
                .Where(s => s.UserId == userId && s.StartTime >= startDate && s.StartTime < endDate)
                .OrderByDescending(s => s.StartTime)
                .ToListAsync();

            var totalUsageMinutes = sessions
                .Where(s => s.EndTime.HasValue)
                .Sum(s => (decimal)(s.EndTime!.Value - s.StartTime).TotalMinutes);

            var averageSessionDuration = sessions.Any(s => s.EndTime.HasValue)
                ? sessions.Where(s => s.EndTime.HasValue)
                    .Average(s => (s.EndTime!.Value - s.StartTime).TotalMinutes)
                : 0;

            var recentSessions = sessions
                .Take(10)
                .Select(s => new UserSessionDetailDto
                {
                    SessionId = s.Id,
                    StartTime = s.StartTime,
                    EndTime = s.EndTime,
                    DurationMinutes = s.EndTime.HasValue
                        ? (decimal)(s.EndTime!.Value - s.StartTime).TotalMinutes
                        : 0,
                    ClientName = s.Client?.Name ?? "Unknown",
                    Status = s.Status.ToString()
                })
                .ToList();

            return new UserUsageReportDto
            {
                UserId = user.Id,
                Username = user.Username,
                Email = user.Email ?? "",
                Profession = user.Profession ?? "",
                TotalSessions = sessions.Count,
                TotalUsageMinutes = totalUsageMinutes,
                AverageSessionDuration = (decimal)averageSessionDuration,
                FirstSessionDate = sessions.Count > 0 ? sessions.Min(s => s.StartTime) : DateTime.MinValue,
                LastSessionDate = sessions.Count > 0 ? sessions.Max(s => s.StartTime) : DateTime.MinValue,
                RecentSessions = recentSessions
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating user usage report for user {UserId}", userId);
            throw;
        }
    }

    public async Task<List<UserUsageReportDto>> GetAllUsersUsageReportAsync(DateTime startDate, DateTime endDate)
    {
        try
        {
            var users = await _context.Users
                .Where(u => u.IsActive)
                .ToListAsync();

            var reports = new List<UserUsageReportDto>();

            foreach (var user in users)
            {
                try
                {
                    var report = await GetUserUsageReportAsync(user.Id, startDate, endDate);
                    reports.Add(report);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not generate report for user {UserId}", user.Id);
                }
            }

            return reports.OrderByDescending(r => r.TotalUsageMinutes).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating all users usage report");
            throw;
        }
    }

    public async Task<ClientUsageReportDto> GetClientUsageReportAsync(int clientId, DateTime startDate, DateTime endDate)
    {
        try
        {
            var client = await _context.Clients
                .FirstOrDefaultAsync(c => c.Id == clientId)
                ?? throw new ArgumentException($"Client with ID {clientId} not found");

            var sessions = await _context.Sessions
                .Include(s => s.User)
                .Where(s => s.ClientId == clientId && s.StartTime >= startDate && s.StartTime < endDate)
                .OrderByDescending(s => s.StartTime)
                .ToListAsync();

            var totalUsageMinutes = sessions
                .Where(s => s.EndTime.HasValue)
                .Sum(s => (decimal)(s.EndTime!.Value - s.StartTime).TotalMinutes);

            // Calculate utilization (simplified)
            var totalPeriodMinutes = (decimal)(endDate - startDate).TotalMinutes;
            var utilizationPercentage = totalPeriodMinutes > 0
                ? totalUsageMinutes / totalPeriodMinutes * 100
                : 0;

            var sessionHistory = sessions
                .Take(20)
                .Select(s => new ClientSessionDto
                {
                    SessionId = s.Id,
                    StartTime = s.StartTime,
                    EndTime = s.EndTime,
                    DurationMinutes = s.EndTime.HasValue
                        ? (decimal)(s.EndTime!.Value - s.StartTime).TotalMinutes
                        : 0,
                    Username = s.User?.Username,
                    Profession = s.User?.Profession ?? "",
                    Status = s.Status.ToString()
                })
                .ToList();

            return new ClientUsageReportDto
            {
                ClientId = client.Id,
                ClientName = client.Name,
                IpAddress = client.IPAddress,
                Status = client.Status.ToString(),
                TotalSessions = sessions.Count,
                TotalUsageMinutes = totalUsageMinutes,
                UtilizationPercentage = Math.Round(utilizationPercentage, 2),
                LastActivity = sessions.Count > 0 ? sessions.Max(s => s.EndTime ?? s.StartTime) : null,
                SessionHistory = sessionHistory
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating client usage report for client {ClientId}", clientId);
            throw;
        }
    }

    public async Task<List<ClientUsageReportDto>> GetAllClientsUsageReportAsync(DateTime startDate, DateTime endDate)
    {
        try
        {
            var clients = await _context.Clients.ToListAsync();
            var reports = new List<ClientUsageReportDto>();

            foreach (var client in clients)
            {
                try
                {
                    var report = await GetClientUsageReportAsync(client.Id, startDate, endDate);
                    reports.Add(report);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not generate report for client {ClientId}", client.Id);
                }
            }

            return reports.OrderByDescending(r => r.TotalUsageMinutes).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating all clients usage report");
            throw;
        }
    }

    public async Task<List<UserComputerUsageReportDto>> GetUserComputerUsageReportAsync(DateTime startUtc, DateTime endUtcExclusive)
    {
        try
        {
            var sessions = await _context.Sessions
                .Include(session => session.User)
                .Include(session => session.Client)
                .Where(session => session.StartTime >= startUtc && session.StartTime < endUtcExclusive)
                .ToListAsync();
            var nowUtc = DateTime.UtcNow;

            return sessions
                .GroupBy(session => new { session.UserId, session.ClientId })
                .Select(group =>
                {
                    var orderedSessions = group.OrderByDescending(session => session.StartTime).ToList();
                    var sessionDetails = orderedSessions.Select(session =>
                    {
                        var actualEndTime = session.EndTime ??
                            (session.Status == SessionStatus.Active ? nowUtc : session.StartTime);
                        var durationMinutes = Math.Max(0m,
                            (decimal)(actualEndTime - session.StartTime).TotalMinutes);

                        return new UserComputerSessionUsageDto
                        {
                            SessionId = session.Id,
                            StartTime = session.StartTime,
                            EndTime = session.EndTime,
                            DurationMinutes = durationMinutes,
                            Status = session.Status.ToString()
                        };
                    }).ToList();
                    var totalUsageMinutes = sessionDetails.Sum(session => session.DurationMinutes);

                    var user = orderedSessions.FirstOrDefault(session => session.User != null)?.User;
                    return new UserComputerUsageReportDto
                    {
                        UserId = group.Key.UserId,
                        Username = user?.Username ?? orderedSessions[0].User?.Username ?? "Guest",
                        Email = user?.Email ?? orderedSessions[0].User?.Email ?? "",
                        Profession = user?.Profession ?? orderedSessions[0].User?.Profession ?? "",
                        ClientId = group.Key.ClientId,
                        ClientName = orderedSessions[0].Client?.Name ?? "Unknown",
                        TotalSessions = sessionDetails.Count,
                        TotalUsageMinutes = totalUsageMinutes,
                        AverageSessionMinutes = totalUsageMinutes / sessionDetails.Count,
                        LastActivity = orderedSessions
                            .Select(session => session.EndTime ??
                                (session.Status == SessionStatus.Active ? nowUtc : session.StartTime))
                            .Max(),
                        Sessions = sessionDetails
                    };
                })
                .OrderByDescending(report => report.TotalUsageMinutes)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error generating user and computer usage report");
            throw;
        }
    }

    public async Task<ExportReportDto> ExportUserUsageReportAsync(DateTime startDate, DateTime endDate, string format = "PDF")
    {
        try
        {
            var reports = await GetAllUsersUsageReportAsync(startDate, endDate);
            var inclusiveEndDate = endDate.AddDays(-1);
            var startWib = ConvertUtcToWib(startDate);
            var endWib = ConvertUtcToWib(inclusiveEndDate);
            var periodText = FormatDateRangeIndonesian(startWib, endWib);
            var fileName = $"Laporan_Penggunaan_Pengguna_{startWib:yyyy-MM-dd}_sd_{endWib:yyyy-MM-dd}";

            return format.ToUpperInvariant() switch
            {
                "PDF" => await GenerateUserUsagePdfExport(reports, fileName, periodText),
                "EXCEL" => await GenerateUserUsageExcelExport(reports, fileName, periodText),
                _ => throw new ArgumentException($"Unsupported format: {format}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting user usage report");
            throw;
        }
    }

    public async Task<ExportReportDto> ExportClientUsageReportAsync(DateTime startDate, DateTime endDate, string format = "PDF")
    {
        try
        {
            var reports = await GetAllClientsUsageReportAsync(startDate, endDate);
            var inclusiveEndDate = endDate.AddDays(-1);
            var startWib = ConvertUtcToWib(startDate);
            var endWib = ConvertUtcToWib(inclusiveEndDate);
            var periodText = FormatDateRangeIndonesian(startWib, endWib);
            var fileName = $"Laporan_Penggunaan_Komputer_{startWib:yyyy-MM-dd}_sd_{endWib:yyyy-MM-dd}";

            return format.ToUpperInvariant() switch
            {
                "PDF" => await GenerateClientUsagePdfExport(reports, fileName, periodText),
                "EXCEL" => await GenerateClientUsageExcelExport(reports, fileName, periodText),
                _ => throw new ArgumentException($"Unsupported format: {format}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting client usage report");
            throw;
        }
    }

    public async Task<ExportReportDto> ExportUserComputerUsageReportAsync(DateTime startDate, DateTime endDate, string format = "PDF")
    {
        try
        {
            var reports = await GetUserComputerUsageReportAsync(startDate, endDate);
            var inclusiveEndDate = endDate.AddDays(-1);
            var startWib = ConvertUtcToWib(startDate);
            var endWib = ConvertUtcToWib(inclusiveEndDate);
            var periodText = FormatDateRangeIndonesian(startWib, endWib);
            var fileName = $"Laporan_Penggunaan_Pengguna_Komputer_{startWib:yyyy-MM-dd}_sd_{endWib:yyyy-MM-dd}";

            return format.ToUpperInvariant() switch
            {
                "PDF" => await GenerateUserComputerUsagePdfExport(reports, fileName, periodText),
                "EXCEL" => await GenerateUserComputerUsageExcelExport(reports, fileName, periodText),
                _ => throw new ArgumentException($"Unsupported format: {format}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting user and computer usage report");
            throw;
        }
    }

    public async Task<ExportReportDto> ExportSystemOverviewReportAsync(string format = "PDF")
    {
        try
        {
            var overview = await GetSystemOverviewAsync();
            var nowWib = ConvertUtcToWib(DateTime.UtcNow);
            var fileName = $"Laporan_Ringkasan_Sistem_{nowWib:yyyy-MM-dd}";

            return format.ToUpperInvariant() switch
            {
                "PDF" => await GenerateSystemOverviewPdfExport(overview, fileName),
                "EXCEL" => await GenerateSystemOverviewExcelExport(overview, fileName),
                _ => throw new ArgumentException($"Unsupported format: {format}")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting system overview report");
            throw;
        }
    }

    private static readonly CultureInfo IdCulture = new("id-ID");
    private static byte[]? _cachedLogoBytes;
    private static readonly object _logoLock = new();

    private static byte[]? GetTubanLogoBytes()
    {
        if (_cachedLogoBytes != null) return _cachedLogoBytes;

        lock (_logoLock)
        {
            if (_cachedLogoBytes != null) return _cachedLogoBytes;

            var possiblePaths = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "wwwroot", "admin", "Tubankab.png"),
                Path.Combine(AppContext.BaseDirectory, "wwwroot", "Tubankab.png"),
                Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "admin", "Tubankab.png"),
                Path.Combine(Directory.GetCurrentDirectory(), "CafeManagement.Server", "wwwroot", "admin", "Tubankab.png"),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "wwwroot", "admin", "Tubankab.png"),
                @"C:\Cafe-Management-main\CafeManagement.Server\wwwroot\admin\Tubankab.png",
                @"C:\Cafe-Management-main\logo_tuban\Tubankab.png"
            };

            foreach (var path in possiblePaths)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        _cachedLogoBytes = File.ReadAllBytes(path);
                        return _cachedLogoBytes;
                    }
                }
                catch
                {
                    // Ignore
                }
            }

            return null;
        }
    }

    public static DateTime ConvertUtcToWib(DateTime utcDateTime)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc), tz);
        }
        catch
        {
            return utcDateTime.AddHours(7);
        }
    }

    private static string FormatTimestampWib(DateTime? dateTime)
    {
        if (!dateTime.HasValue || dateTime.Value == DateTime.MinValue) return "—";
        var wib = ConvertUtcToWib(dateTime.Value);
        return wib.ToString("dd/MM/yyyy HH:mm", IdCulture) + " WIB";
    }

    private static string FormatDurationIndonesian(decimal totalMinutes)
    {
        var totalMins = Math.Max(0, (int)Math.Round(totalMinutes));
        var hours = totalMins / 60;
        var mins = totalMins % 60;
        if (hours == 0) return $"{mins} menit";
        return mins == 0 ? $"{hours} jam" : $"{hours} jam {mins} menit";
    }

    private static string FormatDateRangeIndonesian(DateTime startWib, DateTime endWib)
    {
        var startStr = startWib.ToString("dd MMMM yyyy", IdCulture);
        var endStr = endWib.ToString("dd MMMM yyyy", IdCulture);
        return $"Periode: {startStr} s/d {endStr} WIB";
    }

    private static string TranslateStatusToIndonesian(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "—";
        return status.Trim().ToLowerInvariant() switch
        {
            "online" => "Aktif / Online",
            "offline" => "Mati / Offline",
            "busy" => "Sibuk",
            "pending" => "Menunggu",
            "active" => "Aktif",
            "completed" => "Selesai",
            "terminated" => "Dihentikan",
            "locked" => "Terkunci",
            "idle" => "Siap Pakai",
            _ => status
        };
    }

    private static void RenderPdfHeader(
        ColumnDescriptor header,
        string subTitle,
        string? periodText,
        DateTime nowWib)
    {
        header.Item().Row(row =>
        {
            var logoBytes = GetTubanLogoBytes();
            if (logoBytes != null && logoBytes.Length > 0)
            {
                row.ConstantItem(44).Height(44).Image(logoBytes);
                row.ConstantItem(10);
            }

            row.RelativeItem().Column(col =>
            {
                col.Item().Text("PC MANAGEMENT SYSTEM").FontSize(15).Bold().FontColor(Colors.Blue.Darken3);
                col.Item().Text(subTitle).FontSize(11).SemiBold().FontColor(Colors.Grey.Darken3);
                col.Item().Text("Perpustakaan Umum Daerah Kabupaten Tuban").FontSize(8).FontColor(Colors.Grey.Darken1);
            });

            row.ConstantItem(230).AlignRight().Column(col =>
            {
                if (!string.IsNullOrWhiteSpace(periodText))
                {
                    col.Item().Text(periodText).FontSize(8).FontColor(Colors.Grey.Darken2).SemiBold();
                }
                col.Item().Text($"Waktu Cetak: {nowWib.ToString("dd MMMM yyyy HH:mm", IdCulture)} WIB").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        });

        header.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(Colors.Blue.Darken2);
    }

    private static void RenderPdfFooter(PageDescriptor page)
    {
        page.Footer().PaddingTop(8).Column(footerCol =>
        {
            footerCol.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);
            footerCol.Item().PaddingTop(4).Row(row =>
            {
                row.RelativeItem().Text("Dicetak otomatis oleh PC Management System — Perpustakaan Daerah Tuban").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                row.RelativeItem().AlignRight().Text(text =>
                {
                    text.Span("Halaman ").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                    text.CurrentPageNumber().FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                    text.Span(" dari ").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                    text.TotalPages().FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                });
            });
        });
    }

    private static int RenderExcelHeader(
        IXLWorksheet ws,
        string subTitle,
        string? periodText,
        DateTime nowWib)
    {
        var logoBytes = GetTubanLogoBytes();
        if (logoBytes != null && logoBytes.Length > 0)
        {
            try
            {
                using var ms = new MemoryStream(logoBytes);
                var pic = ws.AddPicture(ms, "TubankabLogo");
                pic.MoveTo(ws.Cell(1, 1), 6, 4);
                pic.Scale(0.18);
            }
            catch
            {
                // Fallback gracefully if image insertion not supported in environment
            }
        }

        ws.Cell(1, 2).Value = "PC MANAGEMENT SYSTEM";
        ws.Cell(1, 2).Style.Font.Bold = true;
        ws.Cell(1, 2).Style.Font.FontSize = 14;
        ws.Cell(1, 2).Style.Font.FontColor = XLColor.FromHtml("#2f6796");

        ws.Cell(2, 2).Value = subTitle;
        ws.Cell(2, 2).Style.Font.Bold = true;
        ws.Cell(2, 2).Style.Font.FontSize = 11;
        ws.Cell(2, 2).Style.Font.FontColor = XLColor.FromHtml("#334155");

        ws.Cell(3, 2).Value = "Perpustakaan Umum Daerah Kabupaten Tuban";
        ws.Cell(3, 2).Style.Font.Italic = true;
        ws.Cell(3, 2).Style.Font.FontSize = 9;
        ws.Cell(3, 2).Style.Font.FontColor = XLColor.FromHtml("#64748b");

        var metaText = $"Waktu Cetak: {nowWib.ToString("dd MMMM yyyy HH:mm", IdCulture)} WIB";
        if (!string.IsNullOrWhiteSpace(periodText))
        {
            metaText = $"{periodText}  |  {metaText}";
        }
        ws.Cell(4, 2).Value = metaText;
        ws.Cell(4, 2).Style.Font.FontSize = 8.5;
        ws.Cell(4, 2).Style.Font.FontColor = XLColor.FromHtml("#64748b");

        return 6;
    }

    private Task<ExportReportDto> GenerateSystemOverviewPdfExport(SystemOverviewDto overview, string fileName)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);

        var pdfData = Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(style => style.FontSize(9));

                page.Header().Column(h => RenderPdfHeader(h, "Laporan Ringkasan Sistem", null, nowWib));

                page.Content().PaddingVertical(14).Column(col =>
                {
                    // Section 1: Ringkasan Metrik
                    col.Item().Text("1. Ringkasan Metrik Utama").FontSize(11).Bold().FontColor(Colors.Blue.Darken3);
                    col.Item().PaddingTop(6).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(3);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(3);
                            cols.RelativeColumn(2);
                        });

                        void MetricCell(string label, string value)
                        {
                            table.Cell().Background(Colors.Grey.Lighten4).Border(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(label).SemiBold();
                            table.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(value);
                        }

                        MetricCell("Total Pengguna", $"{overview.TotalUsers} orang");
                        MetricCell("Pengguna Aktif", $"{overview.ActiveUsers} orang");

                        MetricCell("Total Komputer / Klien", $"{overview.TotalClients} unit");
                        MetricCell("Komputer Aktif / Online", $"{overview.ActiveClients} unit");

                        MetricCell("Sesi Aktif Saat Ini", $"{overview.ActiveSessions} sesi");
                        MetricCell("Rata-rata Durasi Sesi", $"{Math.Round(overview.AverageSessionDuration, 1)} menit");

                        MetricCell("Tingkat Utilisasi Puncak", $"{overview.PeakUtilizationPercentage}%");
                        MetricCell("Kategori Status Klien", $"{overview.ClientStatusDistribution.Count} kategori");
                    });

                    // Section 2: Distribusi Profesi Pengguna
                    col.Item().PaddingTop(16).Text("2. Distribusi Profesi Pengguna").FontSize(11).Bold().FontColor(Colors.Blue.Darken3);
                    col.Item().PaddingTop(6).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(30);
                            cols.RelativeColumn(4);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignCenter().Text("No").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Profesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Jumlah Pengguna").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Persentase").FontColor(Colors.White).SemiBold();
                        });

                        if (overview.ProfessionDistribution.Count == 0)
                        {
                            table.Cell().ColumnSpan(4).Padding(8).Text("Belum ada data profesi pengguna.").Italic();
                        }
                        else
                        {
                            for (int i = 0; i < overview.ProfessionDistribution.Count; i++)
                            {
                                var item = overview.ProfessionDistribution[i];
                                var bg = i % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;

                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).AlignCenter().Text((i + 1).ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(item.Profession);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).AlignRight().Text($"{item.Count} orang");
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).AlignRight().Text($"{item.Percentage.ToString("F1", IdCulture)}%");
                            }
                        }
                    });

                    // Section 3: Distribusi Status Komputer
                    col.Item().PaddingTop(16).Text("3. Distribusi Status Komputer (Klien)").FontSize(11).Bold().FontColor(Colors.Blue.Darken3);
                    col.Item().PaddingTop(6).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(30);
                            cols.RelativeColumn(4);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(2);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignCenter().Text("No").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).Text("Status Komputer").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignRight().Text("Jumlah Unit").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignRight().Text("Persentase").FontColor(Colors.White).SemiBold();
                        });

                        if (overview.ClientStatusDistribution.Count == 0)
                        {
                            table.Cell().ColumnSpan(4).Padding(8).Text("Belum ada data status komputer.").Italic();
                        }
                        else
                        {
                            for (int i = 0; i < overview.ClientStatusDistribution.Count; i++)
                            {
                                var item = overview.ClientStatusDistribution[i];
                                var bg = i % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;

                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).AlignCenter().Text((i + 1).ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).Text(TranslateStatusToIndonesian(item.Status));
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).AlignRight().Text($"{item.Count} unit");
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).AlignRight().Text($"{item.Percentage.ToString("F1", IdCulture)}%");
                            }
                        }
                    });
                });

                RenderPdfFooter(page);
            });
        }).GeneratePdf();

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "SystemOverview",
            Data = pdfData,
            FileName = $"{fileName}.pdf",
            MimeType = "application/pdf"
        });
    }

    private Task<ExportReportDto> GenerateSystemOverviewExcelExport(SystemOverviewDto overview, string fileName)
    {
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Ringkasan Sistem");

        var startRow = RenderExcelHeader(ws, "Laporan Ringkasan Sistem", null, nowWib);

        // Section 1: Metrik Utama
        int row = startRow;
        ws.Cell(row, 1).Value = "1. RINGKASAN METRIK UTAMA";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#2f6796");
        row++;

        ws.Cell(row, 1).Value = "Indikator / Metrik";
        ws.Cell(row, 2).Value = "Nilai";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 2).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Fill.BackgroundColor = XLColor.FromHtml("#2f6796");
        ws.Cell(row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#2f6796");
        ws.Cell(row, 1).Style.Font.FontColor = XLColor.White;
        ws.Cell(row, 2).Style.Font.FontColor = XLColor.White;
        row++;

        var metrics = new (string Label, object Value)[]
        {
            ("Total Pengguna Terdaftar", $"{overview.TotalUsers} orang"),
            ("Pengguna Aktif", $"{overview.ActiveUsers} orang"),
            ("Total Komputer Klien", $"{overview.TotalClients} unit"),
            ("Komputer Online / Aktif", $"{overview.ActiveClients} unit"),
            ("Sesi Aktif Saat Ini", $"{overview.ActiveSessions} sesi"),
            ("Rata-rata Durasi Sesi", $"{Math.Round(overview.AverageSessionDuration, 1)} menit"),
            ("Tingkat Utilisasi Puncak", $"{overview.PeakUtilizationPercentage}%")
        };

        foreach (var m in metrics)
        {
            ws.Cell(row, 1).Value = m.Label;
            ws.Cell(row, 2).Value = m.Value.ToString();
            row++;
        }

        row += 2;
        // Section 2: Distribusi Profesi Pengguna
        ws.Cell(row, 1).Value = "2. DISTRIBUSI PROFESI PENGGUNA";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#2f6796");
        row++;

        ws.Cell(row, 1).Value = "No";
        ws.Cell(row, 2).Value = "Profesi";
        ws.Cell(row, 3).Value = "Jumlah Pengguna";
        ws.Cell(row, 4).Value = "Persentase (%)";
        for (int c = 1; c <= 4; c++)
        {
            ws.Cell(row, c).Style.Font.Bold = true;
            ws.Cell(row, c).Style.Fill.BackgroundColor = XLColor.FromHtml("#2f6796");
            ws.Cell(row, c).Style.Font.FontColor = XLColor.White;
        }
        row++;

        for (int i = 0; i < overview.ProfessionDistribution.Count; i++)
        {
            var p = overview.ProfessionDistribution[i];
            ws.Cell(row, 1).Value = i + 1;
            ws.Cell(row, 2).Value = p.Profession;
            ws.Cell(row, 3).Value = p.Count;
            ws.Cell(row, 4).Value = $"{p.Percentage:F1}%";
            row++;
        }

        row += 2;
        // Section 3: Status Komputer
        ws.Cell(row, 1).Value = "3. DISTRIBUSI STATUS KOMPUTER";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml("#3a8b70");
        row++;

        ws.Cell(row, 1).Value = "No";
        ws.Cell(row, 2).Value = "Status Komputer";
        ws.Cell(row, 3).Value = "Jumlah Unit";
        ws.Cell(row, 4).Value = "Persentase (%)";
        for (int c = 1; c <= 4; c++)
        {
            ws.Cell(row, c).Style.Font.Bold = true;
            ws.Cell(row, c).Style.Fill.BackgroundColor = XLColor.FromHtml("#3a8b70");
            ws.Cell(row, c).Style.Font.FontColor = XLColor.White;
        }
        row++;

        for (int i = 0; i < overview.ClientStatusDistribution.Count; i++)
        {
            var s = overview.ClientStatusDistribution[i];
            ws.Cell(row, 1).Value = i + 1;
            ws.Cell(row, 2).Value = TranslateStatusToIndonesian(s.Status);
            ws.Cell(row, 3).Value = s.Count;
            ws.Cell(row, 4).Value = $"{s.Percentage:F1}%";
            row++;
        }

        ws.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "SystemOverview",
            Data = stream.ToArray(),
            FileName = $"{fileName}.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        });
    }

    private Task<ExportReportDto> GenerateUserUsagePdfExport(List<UserUsageReportDto> reports, string fileName, string periodText)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);

        var pdfData = Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(style => style.FontSize(8.5f));

                page.Header().Column(h => RenderPdfHeader(h, "Laporan Penggunaan Berdasarkan Pengguna", periodText, nowWib));

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(28);
                            cols.RelativeColumn(2.5f);
                            cols.RelativeColumn(3);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(1.2f);
                            cols.RelativeColumn(2.2f);
                            cols.RelativeColumn(1.8f);
                            cols.RelativeColumn(2.5f);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignCenter().Text("No").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Nama Pengguna").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Email").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Profesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Total Sesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Total Penggunaan").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Rata-rata Sesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignCenter().Text("Aktivitas Terakhir").FontColor(Colors.White).SemiBold();
                        });

                        if (reports.Count == 0)
                        {
                            table.Cell().ColumnSpan(8).Padding(12).AlignCenter().Text("Tidak ada data penggunaan pengguna pada periode ini.").Italic();
                        }
                        else
                        {
                            for (int i = 0; i < reports.Count; i++)
                            {
                                var r = reports[i];
                                var bg = i % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;

                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text((i + 1).ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(r.Username);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(string.IsNullOrWhiteSpace(r.Email) ? "—" : r.Email);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(string.IsNullOrWhiteSpace(r.Profession) ? "—" : r.Profession);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(r.TotalSessions.ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(FormatDurationIndonesian(r.TotalUsageMinutes));
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text($"{Math.Round(r.AverageSessionDuration, 1)} m");
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text(FormatTimestampWib(r.LastSessionDate == DateTime.MinValue ? null : r.LastSessionDate));
                            }

                            // Summary row
                            var totalSessions = reports.Sum(r => r.TotalSessions);
                            var totalMinutes = reports.Sum(r => r.TotalUsageMinutes);

                            table.Cell().ColumnSpan(4).Background(Colors.Grey.Lighten3).Padding(5).Text($"Total: {reports.Count} Pengguna").Bold();
                            table.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text($"{totalSessions} sesi").Bold();
                            table.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text(FormatDurationIndonesian(totalMinutes)).Bold();
                            table.Cell().ColumnSpan(2).Background(Colors.Grey.Lighten3).Padding(5).Text("");
                        }
                    });
                });

                RenderPdfFooter(page);
            });
        }).GeneratePdf();

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "UserUsageReport",
            Data = pdfData,
            FileName = $"{fileName}.pdf",
            MimeType = "application/pdf"
        });
    }

    private Task<ExportReportDto> GenerateUserUsageExcelExport(List<UserUsageReportDto> reports, string fileName, string periodText)
    {
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Penggunaan Pengguna");

        var startRow = RenderExcelHeader(ws, "Laporan Penggunaan Berdasarkan Pengguna", periodText, nowWib);

        var headerRow = startRow;
        var headers = new[]
        {
            "No", "Nama Pengguna", "Email", "Profesi", "Total Sesi",
            "Total Penggunaan (Menit)", "Total Penggunaan", "Rata-rata Durasi (Menit)", "Aktivitas Terakhir (WIB)"
        };

        for (int c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#2f6796");
            cell.Style.Font.FontColor = XLColor.White;
        }

        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            var curRow = headerRow + 1 + i;
            ws.Cell(curRow, 1).Value = i + 1;
            ws.Cell(curRow, 2).Value = r.Username;
            ws.Cell(curRow, 3).Value = string.IsNullOrWhiteSpace(r.Email) ? "—" : r.Email;
            ws.Cell(curRow, 4).Value = string.IsNullOrWhiteSpace(r.Profession) ? "—" : r.Profession;
            ws.Cell(curRow, 5).Value = r.TotalSessions;
            ws.Cell(curRow, 6).Value = Math.Round(r.TotalUsageMinutes, 1);
            ws.Cell(curRow, 7).Value = FormatDurationIndonesian(r.TotalUsageMinutes);
            ws.Cell(curRow, 8).Value = Math.Round(r.AverageSessionDuration, 1);
            ws.Cell(curRow, 9).Value = FormatTimestampWib(r.LastSessionDate == DateTime.MinValue ? null : r.LastSessionDate);
        }

        if (reports.Count > 0)
        {
            var sumRow = headerRow + 1 + reports.Count;
            ws.Cell(sumRow, 1).Value = "Total";
            ws.Cell(sumRow, 1).Style.Font.Bold = true;
            ws.Cell(sumRow, 2).Value = $"{reports.Count} Pengguna";
            ws.Cell(sumRow, 2).Style.Font.Bold = true;
            ws.Cell(sumRow, 5).Value = reports.Sum(r => r.TotalSessions);
            ws.Cell(sumRow, 5).Style.Font.Bold = true;
            ws.Cell(sumRow, 6).Value = Math.Round(reports.Sum(r => r.TotalUsageMinutes), 1);
            ws.Cell(sumRow, 6).Style.Font.Bold = true;
            ws.Cell(sumRow, 7).Value = FormatDurationIndonesian(reports.Sum(r => r.TotalUsageMinutes));
            ws.Cell(sumRow, 7).Style.Font.Bold = true;
            ws.Range(sumRow, 1, sumRow, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#e2e8f0");
        }

        ws.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "UserUsageReport",
            Data = stream.ToArray(),
            FileName = $"{fileName}.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        });
    }

    private Task<ExportReportDto> GenerateClientUsagePdfExport(List<ClientUsageReportDto> reports, string fileName, string periodText)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);

        var pdfData = Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(style => style.FontSize(8.5f));

                page.Header().Column(h => RenderPdfHeader(h, "Laporan Penggunaan Berdasarkan Komputer Klien", periodText, nowWib));

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(28);
                            cols.RelativeColumn(2.6f);
                            cols.RelativeColumn(2.4f);
                            cols.RelativeColumn(2.2f);
                            cols.RelativeColumn(1.4f);
                            cols.RelativeColumn(2.2f);
                            cols.RelativeColumn(1.6f);
                            cols.RelativeColumn(2.6f);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignCenter().Text("No").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).Text("Nama Komputer").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).Text("Alamat IP").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignCenter().Text("Status Komputer").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignRight().Text("Total Sesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignRight().Text("Total Penggunaan").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignRight().Text("Utilisasi (%)").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Teal.Darken2).Padding(5).AlignCenter().Text("Aktivitas Terakhir").FontColor(Colors.White).SemiBold();
                        });

                        if (reports.Count == 0)
                        {
                            table.Cell().ColumnSpan(8).Padding(12).AlignCenter().Text("Tidak ada data komputer pada periode ini.").Italic();
                        }
                        else
                        {
                            for (int i = 0; i < reports.Count; i++)
                            {
                                var r = reports[i];
                                var bg = i % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;

                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text((i + 1).ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(r.ClientName);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(string.IsNullOrWhiteSpace(r.IpAddress) ? "—" : r.IpAddress);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text(TranslateStatusToIndonesian(r.Status));
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(r.TotalSessions.ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text($"{(r.TotalUsageMinutes / 60).ToString("F1", IdCulture)} jam");
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text($"{r.UtilizationPercentage.ToString("F1", IdCulture)}%");
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text(FormatTimestampWib(r.LastActivity));
                            }

                            // Summary row
                            var totalSessions = reports.Sum(r => r.TotalSessions);
                            var totalHours = reports.Sum(r => r.TotalUsageMinutes) / 60;

                            table.Cell().ColumnSpan(4).Background(Colors.Grey.Lighten3).Padding(5).Text($"Total: {reports.Count} Unit Komputer").Bold();
                            table.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text($"{totalSessions} sesi").Bold();
                            table.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text($"{totalHours.ToString("F1", IdCulture)} jam").Bold();
                            table.Cell().ColumnSpan(2).Background(Colors.Grey.Lighten3).Padding(5).Text("");
                        }
                    });
                });

                RenderPdfFooter(page);
            });
        }).GeneratePdf();

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "ClientUsageReport",
            Data = pdfData,
            FileName = $"{fileName}.pdf",
            MimeType = "application/pdf"
        });
    }

    private Task<ExportReportDto> GenerateClientUsageExcelExport(List<ClientUsageReportDto> reports, string fileName, string periodText)
    {
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Penggunaan Komputer");

        var startRow = RenderExcelHeader(ws, "Laporan Penggunaan Berdasarkan Komputer Klien", periodText, nowWib);

        var headerRow = startRow;
        var headers = new[]
        {
            "No", "Nama Komputer", "Alamat IP", "Status Komputer", "Total Sesi",
            "Total Penggunaan (Jam)", "Tingkat Utilisasi (%)", "Aktivitas Terakhir (WIB)"
        };

        for (int c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#3a8b70");
            cell.Style.Font.FontColor = XLColor.White;
        }

        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            var curRow = headerRow + 1 + i;
            ws.Cell(curRow, 1).Value = i + 1;
            ws.Cell(curRow, 2).Value = r.ClientName;
            ws.Cell(curRow, 3).Value = string.IsNullOrWhiteSpace(r.IpAddress) ? "—" : r.IpAddress;
            ws.Cell(curRow, 4).Value = TranslateStatusToIndonesian(r.Status);
            ws.Cell(curRow, 5).Value = r.TotalSessions;
            ws.Cell(curRow, 6).Value = Math.Round(r.TotalUsageMinutes / 60, 1);
            ws.Cell(curRow, 7).Value = $"{r.UtilizationPercentage:F1}%";
            ws.Cell(curRow, 8).Value = FormatTimestampWib(r.LastActivity);
        }

        if (reports.Count > 0)
        {
            var sumRow = headerRow + 1 + reports.Count;
            ws.Cell(sumRow, 1).Value = "Total";
            ws.Cell(sumRow, 1).Style.Font.Bold = true;
            ws.Cell(sumRow, 2).Value = $"{reports.Count} Unit Komputer";
            ws.Cell(sumRow, 2).Style.Font.Bold = true;
            ws.Cell(sumRow, 5).Value = reports.Sum(r => r.TotalSessions);
            ws.Cell(sumRow, 5).Style.Font.Bold = true;
            ws.Cell(sumRow, 6).Value = Math.Round(reports.Sum(r => r.TotalUsageMinutes) / 60, 1);
            ws.Cell(sumRow, 6).Style.Font.Bold = true;
            ws.Range(sumRow, 1, sumRow, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#e2e8f0");
        }

        ws.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "ClientUsageReport",
            Data = stream.ToArray(),
            FileName = $"{fileName}.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        });
    }

    private Task<ExportReportDto> GenerateUserComputerUsagePdfExport(List<UserComputerUsageReportDto> reports, string fileName, string periodText)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);

        var pdfData = Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(style => style.FontSize(8.5f));

                page.Header().Column(h => RenderPdfHeader(h, "Laporan Penggunaan Pengguna dan Komputer", periodText, nowWib));

                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(26);
                            cols.RelativeColumn(2.2f);
                            cols.RelativeColumn(2.6f);
                            cols.RelativeColumn(1.8f);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(1);
                            cols.RelativeColumn(2);
                            cols.RelativeColumn(1.5f);
                            cols.RelativeColumn(2.5f);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignCenter().Text("No").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Pengguna").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Email").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Profesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).Text("Komputer Klien").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Sesi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Total Durasi").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignRight().Text("Rata-rata").FontColor(Colors.White).SemiBold();
                            h.Cell().Background(Colors.Blue.Darken2).Padding(5).AlignCenter().Text("Aktivitas Terakhir").FontColor(Colors.White).SemiBold();
                        });

                        if (reports.Count == 0)
                        {
                            table.Cell().ColumnSpan(9).Padding(12).AlignCenter().Text("Tidak ada rekaman penggunaan pada periode ini.").Italic();
                        }
                        else
                        {
                            for (int i = 0; i < reports.Count; i++)
                            {
                                var r = reports[i];
                                var bg = i % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;

                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text((i + 1).ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(r.Username);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(string.IsNullOrWhiteSpace(r.Email) ? "—" : r.Email);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(string.IsNullOrWhiteSpace(r.Profession) ? "—" : r.Profession);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(r.ClientName);
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(r.TotalSessions.ToString());
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(FormatDurationIndonesian(r.TotalUsageMinutes));
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text($"{Math.Round(r.AverageSessionMinutes, 1)} m");
                                table.Cell().Background(bg).BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignCenter().Text(FormatTimestampWib(r.LastActivity));
                            }

                            // Summary row
                            var totalSessions = reports.Sum(r => r.TotalSessions);
                            var totalMinutes = reports.Sum(r => r.TotalUsageMinutes);

                            table.Cell().ColumnSpan(5).Background(Colors.Grey.Lighten3).Padding(5).Text($"Total: {reports.Count} Rekaman Penggunaan").Bold();
                            table.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text($"{totalSessions} sesi").Bold();
                            table.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text(FormatDurationIndonesian(totalMinutes)).Bold();
                            table.Cell().ColumnSpan(2).Background(Colors.Grey.Lighten3).Padding(5).Text("");
                        }
                    });
                });

                RenderPdfFooter(page);
            });
        }).GeneratePdf();

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "UserComputerUsageReport",
            Data = pdfData,
            FileName = $"{fileName}.pdf",
            MimeType = "application/pdf"
        });
    }

    private Task<ExportReportDto> GenerateUserComputerUsageExcelExport(List<UserComputerUsageReportDto> reports, string fileName, string periodText)
    {
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Pengguna dan Komputer");

        var startRow = RenderExcelHeader(ws, "Laporan Penggunaan Pengguna dan Komputer", periodText, nowWib);

        var headerRow = startRow;
        var headers = new[]
        {
            "No", "Nama Pengguna", "Email", "Profesi", "Komputer Klien", "Jumlah Sesi",
            "Total Penggunaan (Menit)", "Total Penggunaan", "Rata-rata Durasi (Menit)", "Aktivitas Terakhir (WIB)"
        };

        for (int c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(headerRow, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#2f6796");
            cell.Style.Font.FontColor = XLColor.White;
        }

        for (int i = 0; i < reports.Count; i++)
        {
            var r = reports[i];
            var curRow = headerRow + 1 + i;
            ws.Cell(curRow, 1).Value = i + 1;
            ws.Cell(curRow, 2).Value = r.Username;
            ws.Cell(curRow, 3).Value = string.IsNullOrWhiteSpace(r.Email) ? "—" : r.Email;
            ws.Cell(curRow, 4).Value = string.IsNullOrWhiteSpace(r.Profession) ? "—" : r.Profession;
            ws.Cell(curRow, 5).Value = r.ClientName;
            ws.Cell(curRow, 6).Value = r.TotalSessions;
            ws.Cell(curRow, 7).Value = Math.Round(r.TotalUsageMinutes, 1);
            ws.Cell(curRow, 8).Value = FormatDurationIndonesian(r.TotalUsageMinutes);
            ws.Cell(curRow, 9).Value = Math.Round(r.AverageSessionMinutes, 1);
            ws.Cell(curRow, 10).Value = FormatTimestampWib(r.LastActivity);
        }

        if (reports.Count > 0)
        {
            var sumRow = headerRow + 1 + reports.Count;
            ws.Cell(sumRow, 1).Value = "Total";
            ws.Cell(sumRow, 1).Style.Font.Bold = true;
            ws.Cell(sumRow, 2).Value = $"{reports.Count} Rekaman";
            ws.Cell(sumRow, 2).Style.Font.Bold = true;
            ws.Cell(sumRow, 6).Value = reports.Sum(r => r.TotalSessions);
            ws.Cell(sumRow, 6).Style.Font.Bold = true;
            ws.Cell(sumRow, 7).Value = Math.Round(reports.Sum(r => r.TotalUsageMinutes), 1);
            ws.Cell(sumRow, 7).Style.Font.Bold = true;
            ws.Cell(sumRow, 8).Value = FormatDurationIndonesian(reports.Sum(r => r.TotalUsageMinutes));
            ws.Cell(sumRow, 8).Style.Font.Bold = true;
            ws.Range(sumRow, 1, sumRow, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#e2e8f0");
        }

        ws.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        return Task.FromResult(new ExportReportDto
        {
            ReportType = "UserComputerUsageReport",
            Data = stream.ToArray(),
            FileName = $"{fileName}.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        });
    }

    public async Task<byte[]> GeneratePdfReportAsync<T>(IEnumerable<T> data, string reportType) where T : class
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var rows = data.ToList();
        var properties = GetExportProperties(typeof(T));
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);

        return Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(style => style.FontSize(8.5f));
                page.Header().Column(header => RenderPdfHeader(header, reportType, null, nowWib));
                page.Content().PaddingVertical(10).Column(content =>
                {
                    if (rows.Count == 0)
                    {
                        content.Item().Padding(12).AlignCenter().Text("Tidak ada data untuk periode yang dipilih.").Italic();
                        return;
                    }

                    if (properties.Length == 0)
                    {
                        content.Item().Padding(12).AlignCenter().Text("Tidak ada data yang dapat diekspor.").Italic();
                        return;
                    }

                    content.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            foreach (var _ in properties)
                                columns.RelativeColumn();
                        });

                        table.Header(header =>
                        {
                            foreach (var property in properties)
                            {
                                header.Cell()
                                    .Background(Colors.Blue.Darken2)
                                    .Padding(5)
                                    .Text(property.Name)
                                    .FontColor(Colors.White)
                                    .SemiBold();
                            }
                        });

                        foreach (var row in rows)
                        {
                            foreach (var property in properties)
                            {
                                table.Cell()
                                    .BorderBottom(0.5f)
                                    .BorderColor(Colors.Grey.Lighten2)
                                    .Padding(5)
                                    .Text(FormatExportValue(property.GetValue(row)))
                                    .FontSize(8);
                            }
                        }
                    });
                });
                RenderPdfFooter(page);
            });
        }).GeneratePdf();
    }

    public async Task<byte[]> GenerateExcelReportAsync<T>(IEnumerable<T> data, string reportType) where T : class
    {
        var rows = data.ToList();
        var properties = GetExportProperties(typeof(T));
        var nowWib = ConvertUtcToWib(DateTime.UtcNow);
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Laporan");

        var headerRow = RenderExcelHeader(worksheet, reportType, null, nowWib);

        for (var column = 0; column < properties.Length; column++)
        {
            var cell = worksheet.Cell(headerRow, column + 1);
            cell.Value = properties[column].Name;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#2f6796");
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            for (var column = 0; column < properties.Length; column++)
            {
                SetExcelValue(
                    worksheet.Cell(headerRow + rowIndex + 1, column + 1),
                    properties[column].GetValue(rows[rowIndex]));
            }
        }

        if (properties.Length > 0)
        {
            worksheet.Range(headerRow, 1, headerRow + Math.Max(rows.Count, 1), properties.Length).SetAutoFilter();
            worksheet.SheetView.FreezeRows(headerRow);
        }

        worksheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static PropertyInfo[] GetExportProperties(Type itemType)
    {
        return itemType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanRead && IsExportValueType(property.PropertyType))
            .ToArray();
    }

    private static bool IsExportValueType(Type propertyType)
    {
        var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        return type == typeof(string)
            || type == typeof(DateTime)
            || type == typeof(DateTimeOffset)
            || type == typeof(decimal)
            || type == typeof(Guid)
            || type == typeof(TimeSpan)
            || type.IsPrimitive
            || type.IsEnum;
    }

    private static string FormatExportValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset dateTimeOffset => dateTimeOffset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    private static void SetExcelValue(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                cell.Value = string.Empty;
                break;
            case int number:
                cell.Value = number;
                break;
            case long number:
                cell.Value = number;
                break;
            case decimal number:
                cell.Value = number;
                break;
            case double number:
                cell.Value = number;
                break;
            case float number:
                cell.Value = number;
                break;
            case bool boolean:
                cell.Value = boolean;
                break;
            case DateTime dateTime:
                cell.Value = dateTime;
                cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
                break;
            default:
                cell.Value = FormatExportValue(value);
                break;
        }
    }

    private async Task<ExportReportDto> GeneratePdfExport<T>(IEnumerable<T> data, string fileName) where T : class
    {
        var pdfData = await GeneratePdfReportAsync(data, fileName);

        return new ExportReportDto
        {
            ReportType = typeof(T).Name,
            Data = pdfData,
            FileName = $"{fileName}.pdf",
            MimeType = "application/pdf"
        };
    }

    private async Task<ExportReportDto> GenerateExcelExport<T>(IEnumerable<T> data, string fileName) where T : class
    {
        var excelData = await GenerateExcelReportAsync(data, fileName);

        return new ExportReportDto
        {
            ReportType = typeof(T).Name,
            Data = excelData,
            FileName = $"{fileName}.xlsx",
            MimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        };
    }
}