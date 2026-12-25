using System.Text.Json.Nodes;
using RaiNexa.Core.Services;
using RaiNexa.Core.Voice;

namespace RaiNexa.Core.Tests;

public static class FastModeTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException("Check failed: " + what);
    }

    /// <summary>A course page: a picture that changes with the lesson, a play button, and "next", which moves with the text above it.</summary>
    private sealed class Course(int lessons) : IAgentEnvironment
    {
        private const int Wide = 1366, High = 768;
        public int Lesson = 1;
        public bool Playing;
        public bool Stuck;
        public int WrongClicks;
        public readonly List<int> Played = [];
        public Action<Course>? AfterClick;
        public (int X, int Y) Play => (600, 300);
        public (int X, int Y) Next => (1100, 600 + (Lesson * 37 % 90));
        public bool Quiz => Lesson > lessons;

        private static void Draw(byte[] screen, int seed, int x, int y, int width, int height, int back)
        {
            // Something like text: dark and light strokes that depend on the seed.
            var random = new Random(seed);
            for (var v = 0; v < height; v += 3)
            {
                for (var u = 0; u < width; u += 3)
                {
                    var ink = random.Next(3) == 0 ? 240 : back;
                    for (var i = 0; i < 9; i++) screen[((y + v + (i / 3)) * Wide) + x + u + (i % 3)] = (byte)ink;
                }
            }
        }

        public Task<ScreenFrame?> LookAsync(bool planning, CancellationToken ct)
        {
            var screen = new byte[Wide * High];
            Array.Fill(screen, (byte)(Quiz ? 200 : 40));
            Draw(screen, 1000 + Lesson, 60, 60, 300, 30, 40); // Title.
            if (Quiz) Draw(screen, 5, 200, 200, 600, 300, 200);
            else
            {
                Draw(screen, 2000 + Lesson, 360, 430, 480, 60, 60); // Description.
                Draw(screen, Playing ? 8 : 7, Play.X - 45, Play.Y - 30, 90, 60, 90);
            }

            // The quiz has a button of the same size and place, with other words.
            Draw(screen, Quiz ? 10 : 9, Next.X - 60, Next.Y - 18, 120, 36, 120);
            return Task.FromResult<ScreenFrame?>(new ScreenFrame(Wide, High, screen));
        }

        public Task<ScreenShot> CaptureAsync(CancellationToken ct) => Task.FromResult(new ScreenShot("data:image/jpeg;base64,AA==", Wide, High, "app", "w"));

        public Task<ActionResult> ExecuteAsync(VoiceAction action, CancellationToken ct)
        {
            if (VoiceControl.ParsePoint(action.Value) is not { } p || action.Kind != VoiceActionKind.ClickAt) return Task.FromResult(new ActionResult());
            bool On((int X, int Y) b) => Math.Abs(p.X - b.X) < 45 && Math.Abs(p.Y - b.Y) < 18;
            if (!Quiz && On(Play)) { Playing = true; Played.Add(Lesson); }
            else if (!Quiz && On(Next) && Playing) { if (!Stuck) Lesson++; Playing = false; }
            else WrongClicks++;
            AfterClick?.Invoke(this);
            return Task.FromResult(new ActionResult());
        }

        public Task<bool> ConfirmAsync(VoiceAction action, string why, CancellationToken ct) => Task.FromResult(false);
        public void Report(int step, string text) { }
    }

    /// <summary>Plays and goes on by hand, one lesson per reply, until fast mode is offered.</summary>
    private static (LlmTransport Transport, List<string> Seen) Ai(Course course, int rounds)
    {
        var seen = new List<string>();
        return ((request, _) =>
        {
            var said = request.JsonBody!["messages"]![1]!["content"]![0]!["text"]!.GetValue<string>();
            seen.Add(said);
            string Click((int X, int Y) b) => $$"""{"type":"click_at","value":"{{b.X + (seen.Count * 3)}},{{b.Y - seen.Count}}"}""";
            var actions = course.Quiz || said.Contains("fast mode did", StringComparison.Ordinal) ? ""
                : said.Contains("FAST MODE READY", StringComparison.Ordinal) ? $$"""{"type":"repeat","value":"{{rounds}}"}"""
                : string.Join(",", Click(course.Play), """{"type":"wait","value":"10"}""", Click(course.Next));
            var status = actions.Length == 0 ? "done" : "continue";
            return Task.FromResult(new LlmResponse(200, System.Text.Encoding.UTF8.GetBytes(new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = $$"""{"say":"x","status":"{{status}}","actions":[{{actions}}]}""" } }),
            }.ToJsonString())));
        }, seen);
    }

    private static AgentOptions Options(bool fast = true) => new(true, false, 60, "m", 5, "", "https://x.y", FastMode: fast, ButtonWaitMilliseconds: 200);

    private static async Task<(AgentResult Result, List<string> Seen)> Run(Course course, int rounds, bool fast = true, LiveTask? task = null)
    {
        var (transport, seen) = Ai(course, rounds);
        return (await new ScreenAgent(course, transport, Options(fast)).RunAsync(task ?? new LiveTask("t"), CancellationToken.None), seen);
    }

    public static async Task TestFastModeDoesTheRestOfTheCourse()
    {
        var course = new Course(12);
        var (result, seen) = await Run(course, 30);
        Check(result.Completed && course.Quiz && course.WrongClicks == 0, $"stops at the quiz: lesson {course.Lesson}, {course.WrongClicks} wrong clicks");
        Check(course.Played.SequenceEqual(Enumerable.Range(1, 12)), "every lesson once: " + string.Join(",", course.Played));
        Check(seen.Count == 4, $"asked the AI {seen.Count} times");
        Check(seen[^1].Contains("fast mode did 10 whole rounds", StringComparison.Ordinal), seen[^1]);

        var slow = new Course(12);
        var (_, asked) = await Run(slow, 30, fast: false);
        Check(slow.Quiz && asked.Count == 13 && !asked[^1].Contains("FAST MODE", StringComparison.Ordinal), $"off: {asked.Count}");
    }

    public static async Task TestFastModeKeepsToTheCount()
    {
        var course = new Course(12);
        await Run(course, 3);
        Check(course.Lesson == 6 && course.Played.Count == 5, $"two learned and three allowed: {course.Lesson}");
    }

    public static async Task TestFastModeStopsWhenNothingAdvances()
    {
        var course = new Course(12) { AfterClick = c => c.Stuck = c.Lesson == 5 };
        var (_, seen) = await Run(course, 30);
        Check(course.Lesson == 5 && course.Played.Count(l => l == 5) == 1 && seen[^1].Contains("not advancing", StringComparison.Ordinal), $"{course.Played.Count} {seen[^1]}");
    }

    public static async Task TestTellsTheAiWhenNothingChanged()
    {
        var course = new Course(3);
        string? told = null;
        var asked = 0;
        LlmTransport transport = (request, _) =>
        {
            told = request.JsonBody!["messages"]![1]!["content"]![0]!["text"]!.GetValue<string>();
            var reply = asked++ == 0
                ? $$"""{"say":"x","status":"continue","actions":[{"type":"click_at","value":"{{course.Play.X}},{{course.Play.Y}}"},{"type":"click_at","value":"300,700"}]}"""
                : """{"say":"x","status":"done","actions":[]}""";
            return Task.FromResult(new LlmResponse(200, System.Text.Encoding.UTF8.GetBytes(new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = reply } }),
            }.ToJsonString())));
        };
        await new ScreenAgent(course, transport, Options()).RunAsync("t", CancellationToken.None);
        Check(told!.ReplaceLineEndings("\n").Contains("600,300 -> ok\n", StringComparison.Ordinal) && told.Contains("300,700 -> ok (but nothing changed on screen)", StringComparison.Ordinal), told);
    }

    public static async Task TestFastModeStopsWhenTheUserSpeaks()
    {
        var task = new LiveTask("t");
        var course = new Course(12) { AfterClick = c => { if (c.Lesson == 6) task.Update("t. The user added: baixa o PDF", false); } };
        var (_, seen) = await Run(course, 30, task: task);
        Check(course.Lesson == 6 && seen[^1].Contains("the user said something", StringComparison.Ordinal), $"{course.Lesson} {seen[^1]}");
    }

    public static async Task TestFastModeLearnsOnlyWhatItCanRepeat()
    {
        var course = new Course(12);
        var frame = (await course.LookAsync(false, CancellationToken.None))!;
        VoiceAction At((int X, int Y) b) => new(VoiceActionKind.ClickAt, $"{b.X},{b.Y}");

        var reading = new FastHands();
        for (var i = 0; i < 4; i++)
        {
            reading.Saw(At(course.Play), frame, true, true);
            reading.Saw(new VoiceAction(VoiceActionKind.ReadPage, "all"), frame, true, true);
            reading.Saw(At(course.Next), frame, true, true);
        }

        Check(reading.Round.Count == 0, "lessons being read stay with the AI");

        // Each picture must differ, or the click before it counts as having done nothing.
        ScreenFrame Other(int i)
        {
            var pixels = (byte[])frame.Pixels.Clone();
            Array.Fill(pixels, (byte)(i % 2 * 200), 0, 400);
            return new ScreenFrame(frame.Width, frame.Height, pixels);
        }

        var useless = new FastHands();
        for (var i = 0; i < 6; i++) useless.Saw(At(course.Next), frame, true, true);
        Check(useless.Round.Count == 0, "clicks that change nothing are not a round");

        var risky = new FastHands();
        for (var i = 0; i < 6; i++) risky.Saw(At(course.Next), Other(i), true, mayRepeat: false);
        Check(risky.Round.Count == 0, "what needs confirmation is never repeated");

        var blank = new FastHands();
        for (var i = 0; i < 6; i++) blank.Saw(At((300, 700)), Other(i), true, true);
        Check(blank.Round.Count == 0, "nothing to recognise there");

        var paused = new FastHands();
        foreach (var seconds in new[] { "30", "45" })
        {
            paused.Saw(At(course.Play), Other(0), true, true);
            // Clicking the name of the lesson that is already open.
            paused.Saw(new VoiceAction(VoiceActionKind.Click, "Aula " + seconds), Other(1), true, true);
            paused.Saw(new VoiceAction(VoiceActionKind.WaitChange, seconds), frame, true, true);
            paused.Saw(At(course.Next), Other(1), true, true);
        }

        Check(paused.Round.Count == 2 && paused.Round[0].Pauses.Count == 0 && paused.Round[1].Pauses is [{ Value: "45" }], "keeps the longest wait");

        // After a quiz answered by the AI, one known step is enough to be back.
        paused.Saw(new VoiceAction(VoiceActionKind.TypeText, "resposta"), frame, true, true);
        Check(paused.Round.Count == 0, "interrupted");
        paused.Saw(At(course.Next), frame, true, true);
        Check(paused.Round.Count == 2 && paused.Round[1].Action.Value == At(course.Next).Value, "picked up again, starting after what was just done");
    }

    public static async Task TestButtonIsFoundOnlyWhenCertain()
    {
        var course = new Course(12);
        var frame = (await course.LookAsync(false, CancellationToken.None))!;
        var look = ButtonLook.At(frame, course.Next.X, course.Next.Y)!;
        course.Lesson = 2;
        var moved = (await course.LookAsync(false, CancellationToken.None))!;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Check(look.Find(moved) == course.Next, "followed the button");
        clock.Stop();
        Check(clock.ElapsedMilliseconds < 1000, $"slow: {clock.ElapsedMilliseconds} ms");
        Console.WriteLine($"     button that moved found in {clock.ElapsedMilliseconds} ms");

        // The same button in two places: a list, where the next one to click is for the AI to say.
        var pixels = (byte[])moved.Pixels.Clone();
        for (var row = -18; row < 18; row++) Array.Copy(pixels, ((course.Next.Y + row) * 1366) + course.Next.X - 60, pixels, ((120 + row) * 1366) + course.Next.X - 60, 120);
        Check(look.Find(new ScreenFrame(1366, 768, pixels)) is null, "two alike: not certain");
        course.Lesson = 13;
        Check(look.Find((await course.LookAsync(false, CancellationToken.None))!) is null, "other words on the button");
    }
}
