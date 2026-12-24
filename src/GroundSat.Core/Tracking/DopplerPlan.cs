// GroundSat - satellite tracking for radio amateurs
// Copyright (C) 2026 Alberto Zagni I2KBD
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace GroundSat.Core.Tracking;

/// <summary>
/// Strategia di correzione Doppler, con gli stessi criteri proposti per OscarWatch (PR #351):
/// FULL corregge entrambe; RX tiene fisso il ricevitore e corregge il trasmettitore; TX il contrario;
/// ISO (isofrequenza, come UP/UP-DV di PstRotator) lascia l'RX dove lo sintonizza l'operatore e fa
/// assorbire al TX anche il Doppler di discesa, così ci si riascolta sempre sulla stessa frequenza.
/// </summary>
public enum DopplerMode { Full, RxFixed, TxFixed, Iso }

/// <summary>Frequenze da impostare a terra (Hz) e frequenze lato satellite a cui corrispondono.</summary>
public sealed record DopplerResult(double RxHz, double? TxHz, double SatDownHz, double? SatUpHz,
                                   bool RxCorrected, bool TxCorrected, DopplerMode Mode);

public static class DopplerPlan
{
    /// <summary>
    /// Isofrequenza solo sui transponder lineari (passabanda in discesa e in salita, modo SSB/CW):
    /// in FM e sui digipeater a frequenza fissa non ha senso e si ricade su <see cref="DopplerMode.RxFixed"/>.
    /// </summary>
    public static bool SupportsIso(Transmitter tx)
    {
        if (tx.UplinkLow is null || tx.DownlinkLow is null) return false;
        string m = ((tx.Mode ?? "") + " " + (tx.UplinkMode ?? "")).ToUpperInvariant();
        bool linearMode = m.Contains("SSB") || m.Contains("USB") || m.Contains("LSB") || m.Contains("CW") || m.Contains("LINEAR");
        bool passband = tx.DownlinkHigh is double dh && dh - tx.DownlinkLow.Value > 1000;
        return linearMode && (passband || tx.IsTransponder);
    }

    /// <summary>
    /// Modo effettivo: senza uplink (beacon, telemetria) solo FULL, l'RX insegue il Doppler;
    /// l'ISO richiesto su un trasmettitore che non lo ammette diventa RX fisso.
    /// </summary>
    public static DopplerMode Effective(Transmitter tx, DopplerMode wanted) =>
        tx.UplinkLow is null ? DopplerMode.Full
        : wanted == DopplerMode.Iso && !SupportsIso(tx) ? DopplerMode.RxFixed : wanted;

    /// <summary>
    /// Frequenza di salita lato satellite che il transponder converte in <paramref name="satDownHz"/>:
    /// diritto (NOR) stesso verso, invertente (REV) verso opposto. Senza passabanda: la salita nominale.
    /// </summary>
    public static double? UplinkForDownlink(Transmitter tx, double satDownHz)
    {
        if (tx.UplinkLow is not double ul) return null;
        if (tx.DownlinkLow is not double dl) return tx.UplinkHz;
        double uh = tx.UplinkHigh is double h && h > ul ? h : ul;
        bool passband = uh - ul > 1000 && tx.DownlinkHigh is double dh && dh - dl > 1000;
        if (!passband) return tx.UplinkHz;
        double off = satDownHz - dl;
        return tx.Invert ? uh - off : ul + off;
    }

    /// <summary>
    /// Di quanto la sintonia è stata spostata a mano dalla nominale (Hz); null se è al suo posto o se si sta scegliendo
    /// un punto dentro la banda di un transponder, dove una nominale non c'è.
    /// </summary>
    public static double? TuningOffset(Transmitter tx, double satDownHz)
    {
        if (tx.DownlinkHz is not double nominal || tx.DownlinkHigh - tx.DownlinkLow > 1000) return null;
        double off = satDownHz - nominal;
        return Math.Abs(off) < 5 ? null : off;             // il pannello mostra i 10 Hz
    }

    /// <summary>
    /// Calcola le frequenze da impostare.
    /// </summary>
    /// <param name="tx">Trasmettitore (beacon o transponder).</param>
    /// <param name="rangeRateKmS">Velocità radiale (km/s, positiva in allontanamento).</param>
    /// <param name="wanted">Strategia scelta dall'operatore.</param>
    /// <param name="satDownHz">Frequenza ascoltata lato satellite (centro del transponder se non scelta).</param>
    /// <param name="isoRxHz">Solo per ISO: frequenza RX a terra sintonizzata dall'operatore.</param>
    public static DopplerResult Compute(Transmitter tx, double rangeRateKmS, DopplerMode wanted,
                                        double? satDownHz = null, double? isoRxHz = null)
    {
        var mode = Effective(tx, wanted);
        double down = satDownHz ?? tx.DownlinkHz ?? 0;

        if (mode == DopplerMode.Iso && isoRxHz is double rxGround)
        {
            // l'RX resta fermo; il satellite emette lì dove l'RX lo sente in questo istante
            double satDown = rxGround / (1 - rangeRateKmS / Doppler.C);
            double? satUp = UplinkForDownlink(tx, satDown);
            return new DopplerResult(rxGround, satUp is double u ? Doppler.Uplink(u, rangeRateKmS) : null,
                                     satDown, satUp, false, satUp is not null, mode);
        }
        if (mode == DopplerMode.Iso) mode = DopplerMode.Full; // ISO senza RX ancora scelto: si parte da FULL

        double? up = UplinkForDownlink(tx, down);
        bool rxCorr = mode is DopplerMode.Full or DopplerMode.TxFixed;
        bool txCorr = mode is DopplerMode.Full or DopplerMode.RxFixed;
        double rx = rxCorr ? Doppler.Downlink(down, rangeRateKmS) : down;
        double? txHz = up is double uu ? (txCorr ? Doppler.Uplink(uu, rangeRateKmS) : uu) : null;
        return new DopplerResult(rx, txHz, down, up, rxCorr, txCorr && up is not null, Effective(tx, wanted) == DopplerMode.Iso ? DopplerMode.Iso : mode);
    }
}
