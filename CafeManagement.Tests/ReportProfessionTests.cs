using Xunit;
using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;
using CafeManagement.Infrastructure.Data;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Enums;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CafeManagement.Tests;

public class ReportProfessionTests
{
    [Fact]
    public async Task ReportService_IncludesUserProfessionInUsageReportsAndOverview()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        using var context = new CafeManagementDbContext(options);
        context.Database.EnsureCreated();

        // Seed users with different professions
        var user1 = new User
        {
            Username = "ani_student",
            Email = "ani@perpus.ac.id",
            Profession = "Mahasiswa",
            Education = "Sarjana (S1 / D4)",
            Role = UserRole.Customer,
            IsActive = true
        };
        var user2 = new User
        {
            Username = "budi_guru",
            Email = "budi@sekolah.sch.id",
            Profession = "Guru / Dosen",
            Education = "Magister (S2)",
            Role = UserRole.Customer,
            IsActive = true
        };
        context.Users.AddRange(user1, user2);
        await context.SaveChangesAsync();

        // Seed client computer
        var client1 = new CafeManagement.Core.Entities.Client
        {
            Name = "PC-PERPUS-01",
            IPAddress = "192.168.1.101",
            Status = ClientStatus.Online
        };
        context.Clients.Add(client1);
        await context.SaveChangesAsync();

        var now = DateTime.UtcNow;
        var session1 = new Session
        {
            UserId = user1.Id,
            ClientId = client1.Id,
            StartTime = now.AddHours(-2),
            EndTime = now.AddHours(-1),
            Status = SessionStatus.Completed
        };
        var session2 = new Session
        {
            UserId = user2.Id,
            ClientId = client1.Id,
            StartTime = now.AddHours(-1),
            EndTime = now,
            Status = SessionStatus.Completed
        };
        context.Sessions.AddRange(session1, session2);
        await context.SaveChangesAsync();

        var reportService = new ReportService(context, NullLogger<ReportService>.Instance);

        // 1. Check System Overview
        var overview = await reportService.GetSystemOverviewAsync();
        Assert.NotNull(overview.ProfessionDistribution);
        Assert.Contains(overview.ProfessionDistribution, p => p.Profession == "Mahasiswa" && p.Count == 1);
        Assert.Contains(overview.ProfessionDistribution, p => p.Profession == "Guru / Dosen" && p.Count == 1);
        Assert.Contains(overview.ProfessionDistribution, p => p.Profession == "Belum Diisi");

        // 2. Check User Usage Report
        var userReport = await reportService.GetUserUsageReportAsync(user1.Id, now.AddDays(-1), now.AddDays(1));
        Assert.Equal("Mahasiswa", userReport.Profession);
        Assert.Equal(user1.Username, userReport.Username);
        Assert.Equal(1, userReport.TotalSessions);

        var allUsersReport = await reportService.GetAllUsersUsageReportAsync(now.AddDays(-1), now.AddDays(1));
        var reportAni = allUsersReport.FirstOrDefault(r => r.UserId == user1.Id);
        var reportBudi = allUsersReport.FirstOrDefault(r => r.UserId == user2.Id);
        Assert.NotNull(reportAni);
        Assert.Equal("Mahasiswa", reportAni.Profession);
        Assert.NotNull(reportBudi);
        Assert.Equal("Guru / Dosen", reportBudi.Profession);

        // 3. Check User & Computer Usage Report
        var userComputerReport = await reportService.GetUserComputerUsageReportAsync(now.AddDays(-1), now.AddDays(1));
        var ucAni = userComputerReport.FirstOrDefault(r => r.UserId == user1.Id);
        Assert.NotNull(ucAni);
        Assert.Equal("Mahasiswa", ucAni.Profession);
        Assert.Equal("PC-PERPUS-01", ucAni.ClientName);

        // 4. Check Export Generation (PDF & Excel contains data)
        var pdfExport = await reportService.ExportUserUsageReportAsync(now.AddDays(-1), now.AddDays(1), "PDF");
        Assert.NotNull(pdfExport.Data);
        Assert.True(pdfExport.Data.Length > 0);

        var excelExport = await reportService.ExportUserUsageReportAsync(now.AddDays(-1), now.AddDays(1), "EXCEL");
        Assert.NotNull(excelExport.Data);
        Assert.True(excelExport.Data.Length > 0);

        var ucPdfExport = await reportService.ExportUserComputerUsageReportAsync(now.AddDays(-1), now.AddDays(1), "PDF");
        Assert.NotNull(ucPdfExport.Data);
        Assert.True(ucPdfExport.Data.Length > 0);

        var ucExcelExport = await reportService.ExportUserComputerUsageReportAsync(now.AddDays(-1), now.AddDays(1), "EXCEL");
        Assert.NotNull(ucExcelExport.Data);
        Assert.True(ucExcelExport.Data.Length > 0);
    }
}
