namespace Karaokous;

// Workers never call SDL. Queue completion handlers for the desktop thread
// so rendering and input see one consistent screen for the entire frame.
internal sealed partial class Desktop
{
    Task? scanTask;
    Task? analysis;
    Task? separation;
    string progress = "";

    void Analyze()
    {
        if (settings.Normalize && analysis?.IsCompleted != false)
            analysis = Task.Run(() => Loudness.Analyze(catalog.Songs, settings, closing.Token));
    }

    void Scan()
    {
        if (scanTask?.IsCompleted == false) return;
        Flash("Scanning songs…");
        scanTask = Task.Run(() =>
        {
            try
            {
                catalog.Scan(settings.Folders, true);
                pending.Enqueue(() =>
                {
                    Analyze();
                    Refresh();
                    Flash($"Loaded {catalog.Songs.Length} songs.");
                });
            }
            catch (Exception error)
            {
                pending.Enqueue(() => Report(error));
            }
        });
    }

    void Separate(Song song)
    {
        if (separation?.IsCompleted == false)
        {
            Flash(progress);
            return;
        }

        void ShowProgress(string message)
        {
            pending.Enqueue(() =>
            {
                progress = message;
                Flash(message);
            });
        }

        bool useRoformer = settings.Roformer;
        progress = "Preparing the off-vocal mix…";
        Flash(progress);
        separation = Task.Run(async () =>
        {
            try
            {
                await Separator.Generate(song, useRoformer, ShowProgress, closing.Token, settings.RequireGpu);

                pending.Enqueue(() =>
                {
                    Scan();
                    Flash("Off-vocal mix ready. Press Ctrl+B to switch.");
                });
            }
            catch (Exception error)
            {
                pending.Enqueue(() => Report(error));
            }
        });
    }
}
