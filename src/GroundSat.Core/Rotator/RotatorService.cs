// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Rotator;

/// <summary>
/// Dialogo con il rotore in un thread proprio: legge la posizione circa ogni secondo, si ricollega
/// da solo se la porta cade, ed esegue l'ultimo comando richiesto (i movimenti più vecchi non ancora
/// inviati sono superati dal nuovo; lo STOP ha la precedenza su tutto).
/// </summary>
public sealed class RotatorService : IDisposable
{
    private readonly Func<IRotatorLink> _open;
    private readonly bool _readElevation;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly object _sync = new();
    private volatile bool _quit;
    private string? _pending;           // movimento da inviare
    private bool _stopPending;

    public RotatorPosition? Position { get; private set; }
    public bool Connected { get; private set; }
    public string Status { get; private set; } = "collegamento…";
    public string? LastCommand { get; private set; }
    public DateTime LastCommandUtc { get; private set; }

    /// <param name="open">Apre il collegamento (es. porta seriale); chiamato di nuovo dopo un errore.</param>
    /// <param name="readElevation">Legge con <c>C2</c> (azimut+elevazione) invece che con <c>C</c>.</param>
    public RotatorService(Func<IRotatorLink> open, bool readElevation)
    {
        _open = open;
        _readElevation = readElevation;
        _thread = new Thread(Run) { IsBackground = true, Name = "GroundSat rotore" };
        _thread.Start();
    }

    /// <summary>Chiede un movimento (gradi); l'ARCO e l'ERC-M accettano l'azimut fino a 450.</summary>
    public void Move(double azDeg, double? elDeg)
    {
        lock (_sync) _pending = Gs232.Move(azDeg, elDeg);
        _wake.Set();
    }

    /// <summary>Ferma subito il rotore e annulla i movimenti in attesa.</summary>
    public void Stop()
    {
        lock (_sync) { _pending = null; _stopPending = true; }
        _wake.Set();
    }

    private void Run()
    {
        IRotatorLink? link = null;
        while (!_quit)
        {
            try
            {
                if (link is null || !link.IsOpen)
                {
                    link?.Dispose();
                    link = _open();
                    Connected = true;
                    Status = "collegato";
                }

                string? cmd;
                bool stop;
                lock (_sync) { cmd = _pending; stop = _stopPending; _pending = null; _stopPending = false; }
                if (stop) Send(link, Gs232.Stop);
                else if (cmd is not null) Send(link, cmd);

                string? reply = link.Exchange(_readElevation ? Gs232.ReadBoth : Gs232.ReadAz, true);
                if (Gs232.TryParse(reply, out var pos))
                {
                    Position = _readElevation ? pos : pos with { ElDeg = null };
                    Status = "collegato";
                }
                else Status = "risposta non riconosciuta: " + reply;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                Connected = false;
                Position = null;
                Status = ex switch
                {
                    TimeoutException => "nessuna risposta",
                    FileNotFoundException => "porta non trovata",
                    UnauthorizedAccessException => "porta occupata da un altro programma",
                    _ => ex.Message,
                };
                link?.Dispose();
                link = null;
                _wake.Wait(3000);   // nuovo tentativo fra 3 s
                _wake.Reset();
                continue;
            }
            _wake.Wait(1000);
            _wake.Reset();
        }
        try { link?.Dispose(); } catch (IOException) { }
        Connected = false;
    }

    private void Send(IRotatorLink link, string cmd)
    {
        link.Exchange(cmd, false);
        LastCommand = cmd;
        LastCommandUtc = DateTime.UtcNow;
        Thread.Sleep(100); // un attimo all'interfaccia prima della lettura
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        _thread.Join(2500);
        _wake.Dispose();
    }
}
