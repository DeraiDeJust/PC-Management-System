using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Operator")]
public class ReportsController : ControllerBase
{
    private readonly IReportService _reportService;
    private readonly ILogger<ReportsController> _logger;

    public ReportsController(IReportService reportService, ILogger<ReportsController> logger)
    {
        _reportService = reportService ?? throw new ArgumentNullException(nameof(reportService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpGet("system-overview")]
    public async Task<ActionResult<SystemOverviewDto>> GetSystemOverview()
    {
        try
        {
            var overview = await _reportService.GetSystemOverviewAsync();
            return Ok(overview);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting system overview");
            return StatusCode(500, "An error occurred while retrieving system overview");
        }
    }

    [HttpGet("user-usage/{userId}")]
    public async Task<ActionResult<UserUsageReportDto>> GetUserUsageReport(
        int userId,
        [FromQuery] DateTime startDate,
        [FromQuery] DateTime endDate)
    {
        try
        {
            if (startDate.Date > endDate.Date)
            {
                return BadRequest("Start date must be before or equal to end date");
            }

            var range = ConvertWibDateRangeToUtc(startDate, endDate);
            var report = await _reportService.GetUserUsageReportAsync(userId, range.StartUtc, range.EndUtcExclusive);
            return Ok(report);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting user usage report for user {UserId}", userId);
            return StatusCode(500, "An error occurred while retrieving user usage report");
        }
    }

    [HttpGet("user-usage")]
    public async Task<ActionResult<List<UserUsageReportDto>>> GetAllUsersUsageReport(
        [FromQuery] DateTime startDate,
        [FromQuery] DateTime endDate)
    {
        try
        {
            if (startDate.Date > endDate.Date)
            {
                return BadRequest("Start date must be before or equal to end date");
            }

            var range = ConvertWibDateRangeToUtc(startDate, endDate);
            var reports = await _reportService.GetAllUsersUsageReportAsync(range.StartUtc, range.EndUtcExclusive);
            return Ok(reports);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting all users usage report");
            return StatusCode(500, "An error occurred while retrieving users usage report");
        }
    }

    [HttpGet("client-usage/{clientId}")]
    public async Task<ActionResult<ClientUsageReportDto>> GetClientUsageReport(
        int clientId,
        [FromQuery] DateTime startDate,
        [FromQuery] DateTime endDate)
    {
        try
        {
            if (startDate.Date > endDate.Date)
            {
                return BadRequest("Start date must be before or equal to end date");
            }

            var range = ConvertWibDateRangeToUtc(startDate, endDate);
            var report = await _reportService.GetClientUsageReportAsync(clientId, range.StartUtc, range.EndUtcExclusive);
            return Ok(report);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting client usage report for client {ClientId}", clientId);
            return StatusCode(500, "An error occurred while retrieving client usage report");
        }
    }

    [HttpGet("client-usage")]
    public async Task<ActionResult<List<ClientUsageReportDto>>> GetAllClientsUsageReport(
        [FromQuery] DateTime startDate,
        [FromQuery] DateTime endDate)
    {
        try
        {
            if (startDate.Date > endDate.Date)
            {
                return BadRequest("Start date must be before or equal to end date");
            }

            var range = ConvertWibDateRangeToUtc(startDate, endDate);
            var reports = await _reportService.GetAllClientsUsageReportAsync(range.StartUtc, range.EndUtcExclusive);
            return Ok(reports);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting all clients usage report");
            return StatusCode(500, "An error occurred while retrieving clients usage report");
        }
    }

    [HttpGet("user-computer-usage")]
    public async Task<ActionResult<List<UserComputerUsageReportDto>>> GetUserComputerUsageReport(
        [FromQuery] DateTime startDate,
        [FromQuery] DateTime endDate)
    {
        try
        {
            if (startDate.Date > endDate.Date)
            {
                return BadRequest("Start date must be before or equal to end date");
            }

            var startUtc = UserTimeTrackingService.ConvertWibToUtc(startDate.Date);
            var endUtcExclusive = UserTimeTrackingService.ConvertWibToUtc(endDate.Date.AddDays(1));
            var reports = await _reportService.GetUserComputerUsageReportAsync(startUtc, endUtcExclusive);
            return Ok(reports);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting user and computer usage report");
            return StatusCode(500, "An error occurred while retrieving user and computer usage report");
        }
    }

    [HttpPost("export/overview")]
    [HttpPost("export/system-overview")]
    public async Task<IActionResult> ExportSystemOverviewReport([FromBody] ReportParametersDto? parameters)
    {
        try
        {
            var format = parameters?.Format ?? "PDF";
            var exportReport = await _reportService.ExportSystemOverviewReportAsync(format);

            if (string.IsNullOrEmpty(exportReport.FileName))
            {
                return BadRequest("Failed to generate export report");
            }

            return File(
                exportReport.Data,
                exportReport.MimeType,
                exportReport.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting system overview report");
            return StatusCode(500, "An error occurred while exporting system overview report");
        }
    }

    [HttpPost("export/user-usage")]
    public async Task<ActionResult<ExportReportDto>> ExportUserUsageReport(
        [FromBody] ReportParametersDto parameters)
    {
        try
        {
            if (parameters.StartDate.Date > parameters.EndDate.Date)
            {
                return BadRequest("Start date must be before or equal to end date");
            }

            var range = ConvertWibDateRangeToUtc(parameters.StartDate, parameters.EndDate);
            var exportReport = await _reportService.ExportUserUsageReportAsync(
                range.StartUtc,
                range.EndUtcExclusive,
                parameters.Format);

            if (string.IsNullOrEmpty(exportReport.FileName))
            {
                return BadRequest("Failed to generate export report");
            }

            return File(
                exportReport.Data,
                exportReport.MimeType,
                exportReport.FileName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting user usage report");
            return StatusCode(500, "An error occurred while exporting user usage report");
        }
    }

    [HttpPost("export/client-usage")]
    public async Task<IActionResult> ExportClientUsageReport([FromBody] ReportParametersDto parameters)
    {
        try
        {
            if (parameters.StartDate.Date > parameters.EndDate.Date)
                return BadRequest("Start date must be before or equal to end date");

            var range = ConvertWibDateRangeToUtc(parameters.StartDate, parameters.EndDate);
            var exportReport = await _reportService.ExportClientUsageReportAsync(
                range.StartUtc,
                range.EndUtcExclusive,
                parameters.Format);

            return File(exportReport.Data, exportReport.MimeType, exportReport.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting client usage report");
            return StatusCode(500, "An error occurred while exporting client usage report");
        }
    }

    [HttpPost("export/user-computer-usage")]
    public async Task<IActionResult> ExportUserComputerUsageReport([FromBody] ReportParametersDto parameters)
    {
        try
        {
            if (parameters.StartDate.Date > parameters.EndDate.Date)
                return BadRequest("Start date must be before or equal to end date");

            var range = ConvertWibDateRangeToUtc(parameters.StartDate, parameters.EndDate);
            var exportReport = await _reportService.ExportUserComputerUsageReportAsync(
                range.StartUtc,
                range.EndUtcExclusive,
                parameters.Format);

            return File(exportReport.Data, exportReport.MimeType, exportReport.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error exporting user and computer usage report");
            return StatusCode(500, "An error occurred while exporting user and computer usage report");
        }
    }

    private static (DateTime StartUtc, DateTime EndUtcExclusive) ConvertWibDateRangeToUtc(DateTime startDate, DateTime endDate)
    {
        var startUtc = UserTimeTrackingService.ConvertWibToUtc(startDate.Date);
        var endUtcExclusive = UserTimeTrackingService.ConvertWibToUtc(endDate.Date.AddDays(1));
        return (startUtc, endUtcExclusive);
    }

}