// Run the conversion queue with simulated conversions, as if the computer had more processors than the CI machine.
// Compiled by smoke-test.ps1 with the compiler of Windows, limited to C# 5.
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using FileConverter;
using FileConverter.ConversionJobs;
using FileConverter.Services;

class TestSettings : ISettingsService
{
    private readonly Settings settings = new Settings();
    public Settings Settings { get { return this.settings; } }
    public bool PostInstallationInitialization() { return true; }
    public bool SaveSettings() { return true; }
    public void RevertSettings() { }
}

class TestServices : IServiceProvider
{
    private readonly TestSettings settings = new TestSettings();
    public object GetService(Type type) { return type == typeof(ISettingsService) ? this.settings : null; }
}

class TestJob : ConversionJob
{
    public static readonly int[] Running = new int[3];
    public static readonly int[] Maximum = new int[3];
    public static int TotalMaximum;
    public static int Duration;
    private readonly ConversionJobCategory category;

    public TestJob(ConversionJobCategory category, string path) : base(new ConversionPreset("Test", OutputType.Png, "jpg"), path) { this.category = category; }

    public override ConversionJobCategory Category { get { return this.category; } }

    protected override void Convert()
    {
        int index = (int)this.category;
        lock (Running)
        {
            Running[index]++;
            Maximum[index] = Math.Max(Maximum[index], Running[index]);
            TotalMaximum = Math.Max(TotalMaximum, Running[0] + Running[1] + Running[2]);
        }

        Thread.Sleep(Duration);
        File.WriteAllText(this.OutputFilePath, "test");
        lock (Running) { Running[index]--; }
    }
}

class Program
{
    static bool succeeded = true;

    static void Check(string folder, int setting, int processors, int images, int heavies, int total)
    {
        string name = "setting " + setting + ", " + processors + " processors";
        Array.Clear(TestJob.Maximum, 0, 3);
        TestJob.TotalMaximum = 0;
        TestJob.Duration = 1000 + total * 200; // Enough to start all the simultaneous conversions on a slow machine.
        TestSettings settings = new TestSettings();
        settings.Settings.MaximumNumberOfSimultaneousConversions = setting;
        ConversionService service = (ConversionService)Activator.CreateInstance(
            typeof(ConversionService), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { settings, processors }, null);
        bool done = false;
        service.ConversionJobsTerminated += (sender, args) => done = args.AllConversionsSucceed;

        // The limited conversions are first: they should not prevent the other ones from starting.
        for (int category = 2; category >= 0; category--)
        {
            for (int index = 0; index < (category == 2 ? 4 : Math.Min(18, total * 2 + 2)); index++)
            {
                string path = Path.Combine(folder, setting + "-" + processors + "-" + category + "-" + index + ".jpg");
                File.WriteAllText(path, "test");
                service.RegisterConversionJob(new TestJob((ConversionJobCategory)category, path));
            }
        }

        service.ConvertFilesAsync();
        service.WaitForConversions();

        string result = TestJob.Maximum[1] + ", " + TestJob.Maximum[2] + ", " + TestJob.TotalMaximum;
        string expected = images + ", " + heavies + ", " + total;
        Console.WriteLine("Queue with " + name + ": " + result + " simultaneous conversions (image, heavy, total)");
        if (!done || result != expected)
        {
            succeeded = false;
            Console.WriteLine("Expected " + expected + " (all conversions succeeded: " + done + ")");
        }
    }

    static int Main(string[] args)
    {
        CommunityToolkit.Mvvm.DependencyInjection.Ioc.Default.ConfigureServices(new TestServices());
        switch (args[1])
        {
            case "0": Check(args[0], 0, 32, 6, 2, 16); break;
            case "1": Check(args[0], 0, 4, 2, 2, 2); break;
            case "2": Check(args[0], 8, 32, 8, 4, 8); break;
            default: throw new ArgumentException("Unknown test: " + args[1]);
        }

        FileConverter.Diagnostics.Debug.Release();
        return succeeded ? 0 : 1;
    }
}
