using System.Buffers.Binary;
using System.Text;

namespace YARL.Tests.WorkerStub;

// A separate executable lets the parent exercise real pipes, cancellation and process exit on every OS.
internal static class Stub
{
    public static int Main(string[] args)
    {
        var input = File.ReadAllLines(args[1]);
        switch (input[0])
        {
            case "wait":
                File.WriteAllText(input[1] + ".tmp", Environment.ProcessId.ToString());
                File.Move(input[1] + ".tmp", input[1]);
                Thread.Sleep(TimeSpan.FromSeconds(15));
                return 1;
            case "exit":
                return int.Parse(input[1]);
            case "reply":
                using (var output = Console.OpenStandardOutput())
                {
                    WriteFrame(output, input[1]);
                    _ = Console.ReadLine();
                    WriteFrame(output, input[2]);
                }
                return 0;
            default:
                return 1;
        }
    }

    private static void WriteFrame(Stream output, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        output.Write(length);
        output.Write(bytes);
        output.Flush();
    }
}
