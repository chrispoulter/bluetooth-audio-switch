using System.CommandLine;
using System.ComponentModel;
using BluetoothAudioSwitch.Bluetooth;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace BluetoothAudioSwitch.Commands;

internal static class McpCommand
{
    public static Command Build(IBluetoothAudioService bluetooth)
    {
        var command = new Command("mcp", "Run as an MCP server for AI agents (stdio).");
        command.SetAction(
            async (_, cancellationToken) =>
            {
                var options = new McpServerOptions
                {
                    ServerInfo = new() { Name = "btaudio", Version = "1.0.0" },
                    ToolCollection = [ConnectTool(bluetooth)],
                };

                await using var transport = new StdioServerTransport(options);
                await using var server = McpServer.Create(transport, options);
                await server.RunAsync(cancellationToken);

                return ExitCodes.Success;
            }
        );

        return command;
    }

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
            }
        );

    internal static async Task<string> ConnectAsync(
        IBluetoothAudioService bluetooth,
        string name,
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
            throw new McpException(error.ToString());
        }

        try
        {
            bluetooth.Connect(device);
        }
        catch (BluetoothAudioException ex)
        {
            throw new McpException(ex.Message);
        }

        return $"Connect request sent to {device.Name}. It can take a few seconds to connect.";
    }
}
