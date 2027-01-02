using System.CommandLine;
using System.ComponentModel;
using BluetoothAudioSwitch.Bluetooth;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Serilog;

namespace BluetoothAudioSwitch.Commands;

internal static class McpCommand
{
    // Resolved per call: Log.Logger is configured after the commands are built.
    private static ILogger Logger => Log.ForContext(typeof(McpCommand));

    public static Command Build(IBluetoothAudioService bluetooth)
    {
        var command = new Command("mcp", "Run as an MCP server for AI agents (stdio).");
        command.SetAction(
            async (_, cancellationToken) =>
            {
                var options = new McpServerOptions
                {
                    ServerInfo = new()
                    {
                        Name = "btaudio",
                        Version = typeof(McpCommand).Assembly.GetName().Version!.ToString(3),
                    },
                    ToolCollection =
                    [
                        ListTool(bluetooth),
                        ConnectTool(bluetooth),
                        DisconnectTool(bluetooth),
                    ],
                };

                await using var transport = new StdioServerTransport(options);
                await using var server = McpServer.Create(transport, options);
                await server.RunAsync(cancellationToken);

                return ExitCodes.Success;
            }
        );

        return command;
    }

    private static McpServerTool ListTool(IBluetoothAudioService bluetooth) =>
        McpServerTool.Create(
            (CancellationToken cancellationToken) => ListAsync(bluetooth, cancellationToken),
            new()
            {
                Name = "list_devices",
                Description =
                    "List paired Bluetooth audio devices and whether each is connected to this PC.",
                ReadOnly = true,
            }
        );

    private static McpServerTool ConnectTool(IBluetoothAudioService bluetooth) =>
        McpServerTool.Create(
            (
                [Description("Device name, or a unique part of it, e.g. \"buds4\".")] string name,
                CancellationToken cancellationToken
            ) => ConnectAsync(bluetooth, name, cancellationToken),
            new()
            {
                Name = "connect_device",
                Description = "Connect a paired Bluetooth audio device to this PC.",
                Destructive = false,
                Idempotent = true,
            }
        );

    private static McpServerTool DisconnectTool(IBluetoothAudioService bluetooth) =>
        McpServerTool.Create(
            (
                [Description("Device name, or a unique part of it, e.g. \"buds4\".")] string name,
                CancellationToken cancellationToken
            ) => DisconnectAsync(bluetooth, name, cancellationToken),
            new()
            {
                Name = "disconnect_device",
                Description = "Disconnect a paired Bluetooth audio device from this PC.",
                Destructive = false,
                Idempotent = true,
            }
        );

    internal static async Task<string> ListAsync(
        IBluetoothAudioService bluetooth,
        CancellationToken cancellationToken
    )
    {
        var devices = (await bluetooth.GetPairedDevicesAsync(cancellationToken))
            .Where(d => d.IsAudio)
            .Select(d => $"{d.Name}: {(d.IsConnected ? "Connected" : "Disconnected")}")
            .ToList();

        return devices.Count == 0
            ? "No paired Bluetooth audio devices found."
            : string.Join('\n', devices);
    }

    internal static async Task<string> ConnectAsync(
        IBluetoothAudioService bluetooth,
        string name,
        CancellationToken cancellationToken
    )
    {
        var device = await InvokeAsync(
            bluetooth,
            name,
            AppCommands.ConnectionAction.Connect,
            cancellationToken
        );
        return $"Connecting to {device.Name}. No need to wait or check unless the user asks.";
    }

    internal static async Task<string> DisconnectAsync(
        IBluetoothAudioService bluetooth,
        string name,
        CancellationToken cancellationToken
    )
    {
        var device = await InvokeAsync(
            bluetooth,
            name,
            AppCommands.ConnectionAction.Disconnect,
            cancellationToken
        );

        return device.Address is null
            ? $"Disconnect request sent to {device.Name}. No need to wait or check unless the user asks."
            : $"Disconnected {device.Name}. No need to wait or check unless the user asks.";
    }

    private static async Task<PairedDevice> InvokeAsync(
        IBluetoothAudioService bluetooth,
        string name,
        AppCommands.ConnectionAction action,
        CancellationToken cancellationToken
    )
    {
        var error = new StringWriter();

        var (device, _) = await AppCommands.FindDeviceAsync(
            bluetooth,
            name,
            error,
            cancellationToken
        );

        if (device is null)
        {
            // McpException messages are passed on to the agent; other exceptions are hidden.
            throw new McpException(error.ToString().TrimEnd());
        }

        try
        {
            if (action == AppCommands.ConnectionAction.Connect)
            {
                bluetooth.Connect(device);
            }
            else
            {
                bluetooth.Disconnect(device);
            }
        }
        catch (BluetoothAudioException ex)
        {
            Logger.Error(ex, "{Action} {Device} failed", action, device.Name);
            throw new McpException(ex.Message);
        }

        return device;
    }
}
