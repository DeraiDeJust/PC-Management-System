using CafeManagement.Application.Commands;
using CafeManagement.Application.DTOs;
using CafeManagement.Application.Queries;
using CafeManagement.Server.Services;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SessionsController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly INotificationService _notificationService;

    public SessionsController(IMediator mediator, INotificationService notificationService)
    {
        _mediator = mediator;
        _notificationService = notificationService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<SessionDto>>> GetAll()
    {
        var result = await _mediator.Send(new GetAllSessionsQuery());
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<SessionDto>> GetById(int id)
    {
        var result = await _mediator.Send(new GetSessionByIdQuery(id));

        if (result == null)
            return NotFound();

        result.IsPaused = Services.SessionTimerService.IsSessionPaused(id);
        result.PauseStartTime = Services.SessionTimerService.GetPauseStartTime(id);

        return Ok(result);
    }

    [HttpGet("active")]
    public async Task<ActionResult<IEnumerable<SessionDto>>> GetActive()
    {
        var result = (await _mediator.Send(new GetActiveSessionsQuery())).ToList();
        foreach (var session in result)
        {
            session.IsPaused = Services.SessionTimerService.IsSessionPaused(session.Id);
            session.PauseStartTime = Services.SessionTimerService.GetPauseStartTime(session.Id);
        }
        return Ok(result);
    }

    [HttpGet("client/{clientId}")]
    public async Task<ActionResult<IEnumerable<SessionDto>>> GetByClient(int clientId)
    {
        var result = await _mediator.Send(new GetSessionsByClientQuery(clientId));
        return Ok(result);
    }

    [HttpGet("active/{clientId}")]
    [AllowAnonymous]
    public async Task<ActionResult<SessionDto?>> GetActiveByClient(int clientId)
    {
        var result = await _mediator.Send(new GetActiveSessionByClientQuery(clientId));

        if (result == null)
            return NotFound();

        result.IsPaused = Services.SessionTimerService.IsSessionPaused(result.Id);
        result.PauseStartTime = Services.SessionTimerService.GetPauseStartTime(result.Id);

        return Ok(result);
    }

    [HttpGet("user/{userId}")]
    public async Task<ActionResult<IEnumerable<SessionDto>>> GetByUser(int userId)
    {
        var result = await _mediator.Send(new GetSessionsByUserQuery(userId));
        return Ok(result);
    }

    [HttpGet("date-range")]
    public async Task<ActionResult<IEnumerable<SessionDto>>> GetByDateRange([FromQuery] DateTime startDate, [FromQuery] DateTime endDate)
    {
        var result = await _mediator.Send(new GetSessionsByDateRangeQuery(startDate, endDate));
        return Ok(result);
    }

    [HttpGet("summary")]
    public async Task<ActionResult<SessionSummaryDto>> GetSummary()
    {
        var result = await _mediator.Send(new GetSessionSummaryQuery());
        return Ok(result);
    }

    [HttpPost]
    public async Task<ActionResult<SessionDto>> Create([FromBody] CreateSessionDto createSessionDto)
    {
        try
        {
            var result = await _mediator.Send(new CreateSessionCommand(createSessionDto));
            if (result != null)
            {
                await _notificationService.NotifySessionStarted(result);
            }
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{id}/end")]
    [AllowAnonymous]
    public async Task<ActionResult<SessionDto>> EndSession(int id)
    {
        try
        {
            var result = await _mediator.Send(new EndSessionCommand(id));
            if (result != null)
            {
                await _notificationService.NotifySessionEnded(result);
            }
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{id}/extend")]
    public async Task<ActionResult<SessionDto>> ExtendSession(int id, [FromBody] ExtendSessionDto extendSessionDto)
    {
        try
        {
            var result = await _mediator.Send(new ExtendSessionCommand(id, extendSessionDto));
            if (result != null)
            {
                await _notificationService.NotifySessionExtended(result);
            }
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPut("{id}/status")]
    public async Task<ActionResult<SessionDto>> UpdateStatus(int id, [FromBody] int status)
    {
        try
        {
            var sessionStatus = (Core.Enums.SessionStatus)status;
            var result = await _mediator.Send(new UpdateSessionStatusCommand(id, sessionStatus));
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [HttpPost("{id}/pause")]
    [AllowAnonymous]
    public async Task<ActionResult> PauseSession(int id)
    {
        var pauseTime = DateTime.UtcNow;
        Services.SessionTimerService.PauseSession(id, pauseTime);
        var session = await _mediator.Send(new GetSessionByIdQuery(id));
        if (session != null)
        {
            await _notificationService.NotifySessionPaused(id, session.ClientId, pauseTime);
        }
        return Ok(new { message = $"Session {id} paused", isPaused = true, pauseStartTime = pauseTime });
    }

    [HttpPost("{id}/resume")]
    [AllowAnonymous]
    public async Task<ActionResult> ResumeSession(int id)
    {
        var pauseStart = Services.SessionTimerService.ResumeSession(id);
        SessionDto? sessionDto = null;
        if (pauseStart.HasValue)
        {
            var pausedSeconds = (DateTime.UtcNow - pauseStart.Value).TotalSeconds;
            if (pausedSeconds > 0)
            {
                using var scope = HttpContext.RequestServices.CreateScope();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<Core.Interfaces.IUnitOfWork>();
                var mapper = scope.ServiceProvider.GetRequiredService<AutoMapper.IMapper>();
                var session = await unitOfWork.Sessions.GetByIdAsync(id);
                if (session != null)
                {
                    session.StartTime = session.StartTime.AddSeconds(pausedSeconds);
                    session.UpdatedAt = DateTime.UtcNow;
                    await unitOfWork.Sessions.UpdateAsync(session);
                    await unitOfWork.SaveChangesAsync();
                    sessionDto = mapper.Map<SessionDto>(session);
                }
            }
        }

        if (sessionDto == null)
        {
            sessionDto = await _mediator.Send(new GetSessionByIdQuery(id));
        }

        if (sessionDto != null)
        {
            sessionDto.IsPaused = false;
            sessionDto.PauseStartTime = null;
            await _notificationService.NotifySessionResumed(id, sessionDto.ClientId, sessionDto);
            await _notificationService.NotifySessionExtended(sessionDto);
        }

        return Ok(new { message = $"Session {id} resumed" });
    }
}