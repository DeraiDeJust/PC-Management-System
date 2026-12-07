namespace CafeManagement.Application.DTOs;

public sealed class ClientSystemInfoDto
{
    public ClientHardwareInfoDto Hardware { get; set; } = new();
    public ClientOperatingSystemInfoDto OperatingSystem { get; set; } = new();
    public ClientProcessorInfoDto Processor { get; set; } = new();
    public ClientMemoryInfoDto Memory { get; set; } = new();
    public List<ClientDiskInfoDto> DiskDrives { get; set; } = new();
    public List<ClientNetworkAdapterInfoDto> NetworkAdapters { get; set; } = new();
    public ClientProcessInfoDto Processes { get; set; } = new();
    public DateTime LastUpdated { get; set; }
    public bool IsCached { get; set; }
    public bool IsOnline { get; set; } = true;
}

public sealed class ClientHardwareInfoDto
{
    public string ComputerName { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Processor { get; set; } = string.Empty;
    public string BiosVersion { get; set; } = string.Empty;
}

public sealed class ClientOperatingSystemInfoDto
{
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public string InstallDate { get; set; } = string.Empty;
    public string Uptime { get; set; } = string.Empty;
}

public sealed class ClientProcessorInfoDto
{
    public double UsagePercentage { get; set; }
}

public sealed class ClientMemoryInfoDto
{
    public long Total { get; set; }
    public long Available { get; set; }
    public long Used { get; set; }
    public double PercentageUsed { get; set; }
}

public sealed class ClientDiskInfoDto
{
    public string Name { get; set; } = string.Empty;
    public string DriveType { get; set; } = string.Empty;
    public long TotalSize { get; set; }
    public long FreeSpace { get; set; }
    public double PercentageUsed { get; set; }
}

public sealed class ClientNetworkAdapterInfoDto
{
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string MacAddress { get; set; } = string.Empty;
}

public sealed class ClientProcessInfoDto
{
    public int Total { get; set; }
    public string ClientAgentState { get; set; } = string.Empty;
}