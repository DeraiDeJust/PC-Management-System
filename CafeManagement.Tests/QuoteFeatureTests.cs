using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using CafeManagement.Application.DTOs;
using CafeManagement.Core.Entities;
using CafeManagement.Infrastructure.Data;
using CafeManagement.Server.Controllers;
using CafeManagement.Server.Hubs;

namespace CafeManagement.Tests;

public class QuoteFeatureTests
{
    private class FakeClient : ICafeManagementHubClient
    {
        public QuoteSettingsDto? LastBroadcastedSettings { get; private set; }
        public QuoteDto? LastBroadcastedQuote { get; private set; }

        public Task ReceiveQuote(QuoteDto quote, int displayDurationSeconds)
        {
            LastBroadcastedQuote = quote;
            return Task.CompletedTask;
        }

        public Task UpdateQuoteSettings(QuoteSettingsDto settings)
        {
            LastBroadcastedSettings = settings;
            return Task.CompletedTask;
        }

        public Task ClientStatusUpdated(ClientDto client) => Task.CompletedTask;
        public Task SessionStarted(SessionDto session) => Task.CompletedTask;
        public Task SessionEnded(SessionDto session) => Task.CompletedTask;
        public Task SessionExtended(SessionDto session) => Task.CompletedTask;
        public Task ClientScreenshotReceived(int clientId, byte[] imageData) => Task.CompletedTask;
        public Task SystemMessage(string message) => Task.CompletedTask;
        public Task ReceiveScreenshot(byte[] imageData) => Task.CompletedTask;
        public Task ReceiveRemoteCommand(byte[] commandData) => Task.CompletedTask;
        public Task ReceiveTextMessage(string message) => Task.CompletedTask;
        public Task SetLockScreenState(bool isLocked) => Task.CompletedTask;
        public Task SetTimeWarning(int minutes) => Task.CompletedTask;
        public Task UnlockWorkstation() => Task.CompletedTask;
        public Task LockWorkstation() => Task.CompletedTask;
        public Task StartRemoteControl() => Task.CompletedTask;
        public Task StopRemoteControl() => Task.CompletedTask;
        public Task ClientDisconnected(int clientId) => Task.CompletedTask;
        public Task ApplyRestrictions(RestrictionPolicySnapshotDto policy) => Task.CompletedTask;
        public Task GetSystemInfo(Guid requestId) => Task.CompletedTask;
        public Task StartScreenStreaming(int fps, int quality, double scale) => Task.CompletedTask;
        public Task StopScreenStreaming() => Task.CompletedTask;
    }

    private class FakeClients : IHubClients<ICafeManagementHubClient>
    {
        public FakeClient ClientInstance { get; } = new();
        public ICafeManagementHubClient All => ClientInstance;
        public ICafeManagementHubClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => ClientInstance;
        public ICafeManagementHubClient Client(string connectionId) => ClientInstance;
        public ICafeManagementHubClient Clients(IReadOnlyList<string> connectionIds) => ClientInstance;
        public ICafeManagementHubClient Group(string groupName) => ClientInstance;
        public ICafeManagementHubClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => ClientInstance;
        public ICafeManagementHubClient Groups(IReadOnlyList<string> groupNames) => ClientInstance;
        public ICafeManagementHubClient User(string userId) => ClientInstance;
        public ICafeManagementHubClient Users(IReadOnlyList<string> userIds) => ClientInstance;
    }

    private class FakeHubContext : IHubContext<CafeManagementHub, ICafeManagementHubClient>
    {
        public FakeClients FakeClientsInstance { get; } = new();
        public IHubClients<ICafeManagementHubClient> Clients => FakeClientsInstance;
        public IGroupManager Groups => throw new NotImplementedException();
    }

    private (CafeManagementDbContext Context, SqliteConnection Connection) CreateInMemorySqliteContext()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        var context = new CafeManagementDbContext(options);
        context.Database.EnsureCreated();
        return (context, connection);
    }

    [Fact]
    public void Quote_Entity_DefaultValues_AreCorrect()
    {
        var quote = new Quote
        {
            Text = "Pendidikan adalah senjata paling mematikan di dunia.",
            Author = "Nelson Mandela",
            Category = "Motivasi",
            IsActive = true
        };

        Assert.Equal("Pendidikan adalah senjata paling mematikan di dunia.", quote.Text);
        Assert.Equal("Nelson Mandela", quote.Author);
        Assert.Equal("Motivasi", quote.Category);
        Assert.True(quote.IsActive);
        Assert.True(quote.CreatedAt <= DateTime.UtcNow);
    }

    [Fact]
    public void QuoteSettings_Entity_DefaultValues_AreCorrect()
    {
        var settings = new QuoteSettings();

        Assert.Equal(0, settings.Id);
        Assert.True(settings.IsEnabled);
        Assert.Equal(5, settings.IntervalMinutes);
        Assert.Equal(15, settings.DisplayDurationSeconds);
        Assert.Equal("Random", settings.DisplayMode);
    }

    [Fact]
    public async Task QuotesController_GetAll_ReturnsQuotes()
    {
        var (context, connection) = CreateInMemorySqliteContext();
        using (connection)
        using (context)
        {
            var fakeHub = new FakeHubContext();
            var logger = NullLogger<QuotesController>.Instance;
            var controller = new QuotesController(context, fakeHub, logger);

            var result = await controller.GetAllQuotes(CancellationToken.None);
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            var quotes = Assert.IsAssignableFrom<IEnumerable<QuoteDto>>(okResult.Value);

            Assert.NotEmpty(quotes);
        }
    }

    [Fact]
    public async Task QuotesController_CreateAndUpdateQuote_WorksCorrectly()
    {
        var (context, connection) = CreateInMemorySqliteContext();
        using (connection)
        using (context)
        {
            var fakeHub = new FakeHubContext();
            var logger = NullLogger<QuotesController>.Instance;
            var controller = new QuotesController(context, fakeHub, logger);

            // 1. Create new quote
            var newQuote = new SaveQuoteRequest
            {
                Text = "Membaca adalah jendela dunia.",
                Author = "Anonim",
                Category = "Literasi",
                IsActive = true
            };

            var createResult = await controller.CreateQuote(newQuote, CancellationToken.None);
            var createdOk = Assert.IsType<CreatedAtActionResult>(createResult.Result);
            var createdDto = Assert.IsType<QuoteDto>(createdOk.Value);

            Assert.True(createdDto.Id > 0);
            Assert.Equal("Membaca adalah jendela dunia.", createdDto.Text);

            // 2. Update quote
            var updateRequest = new SaveQuoteRequest
            {
                Text = "Membaca adalah jendela ilmu pengetahuan.",
                Author = "Pepatah",
                Category = "Pendidikan",
                IsActive = false
            };

            var updateResult = await controller.UpdateQuote(createdDto.Id, updateRequest, CancellationToken.None);
            var updatedOk = Assert.IsType<OkObjectResult>(updateResult.Result);
            var updatedDto = Assert.IsType<QuoteDto>(updatedOk.Value);

            Assert.Equal(createdDto.Id, updatedDto.Id);
            Assert.Equal("Membaca adalah jendela ilmu pengetahuan.", updatedDto.Text);
            Assert.False(updatedDto.IsActive);
        }
    }

    [Fact]
    public async Task QuotesController_DeleteQuote_RemovesQuote()
    {
        var (context, connection) = CreateInMemorySqliteContext();
        using (connection)
        using (context)
        {
            var fakeHub = new FakeHubContext();
            var logger = NullLogger<QuotesController>.Instance;
            var controller = new QuotesController(context, fakeHub, logger);

            var quote = new Quote
            {
                Text = "Quote untuk dihapus",
                Author = "Tester",
                IsActive = true
            };
            context.Quotes.Add(quote);
            await context.SaveChangesAsync();

            var deleteResult = await controller.DeleteQuote(quote.Id, CancellationToken.None);
            Assert.IsType<NoContentResult>(deleteResult);

            var deleted = await context.Quotes.FindAsync(quote.Id);
            Assert.Null(deleted);
        }
    }

    [Fact]
    public async Task QuotesController_SaveSettings_UpdatesIntervalAndDuration()
    {
        var (context, connection) = CreateInMemorySqliteContext();
        using (connection)
        using (context)
        {
            var fakeHub = new FakeHubContext();
            var logger = NullLogger<QuotesController>.Instance;
            var controller = new QuotesController(context, fakeHub, logger);

            var newSettings = new SaveQuoteSettingsRequest
            {
                IsEnabled = true,
                IntervalMinutes = 10,
                DisplayDurationSeconds = 25,
                DisplayMode = "Sequential"
            };

            var result = await controller.UpdateSettings(newSettings, CancellationToken.None);
            var okResult = Assert.IsType<OkObjectResult>(result.Result);
            var settingsDto = Assert.IsType<QuoteSettingsDto>(okResult.Value);

            Assert.Equal(10, settingsDto.IntervalMinutes);
            Assert.Equal(25, settingsDto.DisplayDurationSeconds);
            Assert.Equal("Sequential", settingsDto.DisplayMode);

            // Verify SignalR broadcast was called on fake client
            Assert.NotNull(fakeHub.FakeClientsInstance.ClientInstance.LastBroadcastedSettings);
            Assert.Equal(10, fakeHub.FakeClientsInstance.ClientInstance.LastBroadcastedSettings.IntervalMinutes);
            Assert.Equal(25, fakeHub.FakeClientsInstance.ClientInstance.LastBroadcastedSettings.DisplayDurationSeconds);
        }
    }

    [Fact]
    public async Task QuotesController_BroadcastQuote_InvokesHubClient()
    {
        var (context, connection) = CreateInMemorySqliteContext();
        using (connection)
        using (context)
        {
            var fakeHub = new FakeHubContext();
            var logger = NullLogger<QuotesController>.Instance;
            var controller = new QuotesController(context, fakeHub, logger);

            var quote = await context.Quotes.FirstAsync();
            var request = new BroadcastQuoteRequest
            {
                QuoteId = quote.Id,
                DisplayDurationSeconds = 20
            };

            var result = await controller.BroadcastQuote(request, CancellationToken.None);
            var okResult = Assert.IsType<OkObjectResult>(result);

            Assert.NotNull(fakeHub.FakeClientsInstance.ClientInstance.LastBroadcastedQuote);
            Assert.Equal(quote.Text, fakeHub.FakeClientsInstance.ClientInstance.LastBroadcastedQuote.Text);
        }
    }
}

