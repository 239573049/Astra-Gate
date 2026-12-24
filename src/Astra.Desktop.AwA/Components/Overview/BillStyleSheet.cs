namespace Astra.Desktop.Components.Overview;

/// <summary>
/// The daily bill's two looks as CSS: the rules of <c>web/src/components/bill/bill.css</c> with a class where the web selects by tag — change them
/// together. A bill is a picture that gets saved and shared, so its colors are fixed (no theme tokens) and its fonts are the system's.
/// </summary>
internal static class BillStyleSheet
{
    /// <summary>A · the thermal receipt, 372 px wide.</summary>
    public const string Receipt = """
        .bill-rc { width: 372px; color: #1d1d1b; line-height: 1.5; font-size: 12px; font-family: "SF Mono", ui-monospace, Menlo, Consolas, "PingFang SC", "Microsoft YaHei UI", monospace; font-variant-numeric: tabular-nums; }
        .bill-rc .paper { background: #fdfcf8; padding: 26px 26px 28px; display: flex; flex-direction: column; gap: 16px; }
        .bill-rc .head { display: flex; flex-direction: column; align-items: center; gap: 8px; text-align: center; }
        .bill-rc .logo { width: 60px; height: 60px; border-radius: 14px; border: 2px solid #1d1d1b; overflow: hidden; background: #fff; }
        .bill-rc .brand { font-size: 21px; font-weight: 800; letter-spacing: 0.32em; margin-right: -0.32em; line-height: 1.3; }
        .bill-rc .sub { font-size: 11px; color: #5b5750; letter-spacing: 0.06em; }
        .bill-rc .dbl { height: 4px; border-top: 1px solid #1d1d1b; border-bottom: 1px solid #1d1d1b; }
        .bill-rc .kv { display: flex; justify-content: space-between; gap: 12px; font-size: 12px; line-height: 21px; }
        .bill-rc .kv-k { color: #5b5750; }
        .bill-rc .prov { display: flex; flex-direction: column; gap: 8px; }
        .bill-rc .prov-h { display: flex; justify-content: space-between; gap: 12px; font-size: 13px; font-weight: 800; letter-spacing: 0.05em; }
        .bill-rc .prov-n { flex: none; }
        .bill-rc .m { padding-left: 14px; display: flex; flex-direction: column; gap: 2px; }
        .bill-rc .m-l { display: flex; justify-content: space-between; gap: 12px; font-size: 12.5px; }
        .bill-rc .m-n { min-width: 0; overflow-wrap: anywhere; }
        .bill-rc .m-c { font-weight: 600; flex: none; }
        .bill-rc .m-s { font-size: 11px; color: #6b675f; }
        .bill-rc .sum { display: flex; align-items: flex-end; gap: 6px; padding-left: 14px; font-size: 12px; font-weight: 600; }
        .bill-rc .fill { flex: 1; margin-bottom: 7.5px; }
        .bill-rc .none { font-size: 12px; color: #6b675f; text-align: center; padding: 6px 0; }
        .bill-rc .total { display: flex; justify-content: space-between; align-items: baseline; gap: 12px; }
        .bill-rc .total-k { font-size: 13px; font-weight: 800; letter-spacing: 0.08em; }
        .bill-rc .total-v { font-size: 34px; font-weight: 800; letter-spacing: -0.02em; line-height: 1.1; }
        .bill-rc .note { font-size: 10.5px; color: #6b675f; text-align: center; line-height: 1.6; }
        .bill-rc .barcode { margin: 4px auto 0; }
        .bill-rc .code { font-size: 11px; letter-spacing: 0.3em; margin: -8px -0.3em 0 0; text-align: center; }
        .bill-rc .thanks { font-size: 12px; font-weight: 800; text-align: center; letter-spacing: 0.12em; }
        .bill-rc .site { margin-top: -10px; }
        """;

    /// <summary>E · the comic page: 620 px plus its 8 px hard shadow, which sits inside the exported box so a saved image keeps it.</summary>
    public const string Manga = """
        .bill-mg-frame { padding: 0 8px 8px 0; width: 628px; line-height: 1.5; }
        .bill-mg { width: 620px; background: #fffdf5; color: #111; padding: 28px; display: flex; flex-direction: column; gap: 20px; border: 3px solid #111; box-shadow: 8px 8px 0 #111; font-size: 13px; font-family: -apple-system, "PingFang SC", "Segoe UI", "Microsoft YaHei UI", system-ui, sans-serif; font-variant-numeric: tabular-nums; }
        .bill-mg .top { display: grid; grid-template-columns: 176px minmax(0, 1fr); gap: 26px; }
        .bill-mg .face { width: 176px; height: 176px; border: 3px solid #111; overflow: hidden; background: #fff; }
        .bill-mg .say { display: flex; flex-direction: column; justify-content: space-between; gap: 12px; min-width: 0; }
        .bill-mg .kicker { display: flex; justify-content: space-between; gap: 8px; font-weight: 900; font-size: 12px; letter-spacing: 0.14em; }
        .bill-mg .bubble { position: relative; border: 3px solid #111; border-radius: 28px; background: #fff; padding: 14px 20px; font-size: 18px; font-weight: 700; line-height: 1.5; }
        .bill-mg .tail { position: absolute; left: -26px; top: 36px; }
        .bill-mg .amount { font-style: italic; font-weight: 900; font-size: 26px; color: #d7261e; letter-spacing: 0.02em; }
        .bill-mg .strip { background: #111; color: #fffdf5; display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 10px 18px; }
        .bill-mg .strip-t { font-size: 28px; font-weight: 900; letter-spacing: 0.06em; }
        .bill-mg .strip-f { font-style: italic; font-weight: 900; font-size: 16px; letter-spacing: 0.06em; }
        .bill-mg .grid2 { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 18px; align-items: start; }
        .bill-mg .panel { border: 3px solid #111; background: #fff; box-shadow: 5px 5px 0 #111; min-width: 0; }
        .bill-mg .panel-h { background: #111; color: #fff; display: flex; justify-content: space-between; align-items: baseline; gap: 8px; padding: 7px 12px; font-weight: 900; font-size: 15px; }
        .bill-mg .panel-c { font-style: italic; font-size: 18px; flex: none; }
        .bill-mg .grow { min-width: 0; overflow-wrap: anywhere; }
        .bill-mg .mr { padding: 9px 12px; display: flex; flex-direction: column; gap: 2px; }
        .bill-mg .mr-l { display: flex; justify-content: space-between; gap: 8px; font-size: 13px; font-weight: 700; }
        .bill-mg .fixed-w { flex: none; }
        .bill-mg .mr-s { font-size: 11px; color: #444; font-weight: 500; }
        .bill-mg .none { border: 3px dashed #111; padding: 22px; text-align: center; font-weight: 700; font-size: 14px; }
        .bill-mg .tot { position: relative; border: 3px solid #111; padding: 18px; display: flex; background: #fff; }
        .bill-mg .tone { position: absolute; left: 0; top: 0; right: 0; bottom: 0; }
        .bill-mg .tot-in { position: relative; background: #fff; border: 3px solid #111; padding: 14px 22px 16px; display: flex; flex-direction: column; gap: 6px; }
        .bill-mg .tot-k { font-weight: 900; font-size: 14px; letter-spacing: 0.1em; }
        .bill-mg .tot-v { font-style: italic; font-weight: 900; font-size: 64px; line-height: 1; color: #d7261e; letter-spacing: 0.01em; text-shadow: 3px 3px 0 #111; }
        .bill-mg .tot-s { font-size: 12px; font-weight: 700; }
        .bill-mg .seal { position: absolute; right: 34px; top: 50%; transform: translateY(-50%) rotate(-14deg); width: 124px; height: 124px; border-radius: 50%; border: 4px solid #d7261e; color: #d7261e; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 2px; background: rgb(255 253 245 / 0.92); }
        .bill-mg .ring { position: absolute; left: 4px; top: 4px; right: 4px; bottom: 4px; border-radius: 50%; border: 2px solid #d7261e; }
        .bill-mg .seal-w { font-style: italic; font-weight: 900; font-size: 22px; letter-spacing: 0.06em; line-height: 1; }
        .bill-mg .seal-s { font-size: 12px; font-weight: 900; letter-spacing: 0.2em; margin-right: -0.2em; }
        .bill-mg .ft { display: flex; justify-content: space-between; gap: 12px; font-size: 11px; font-weight: 700; }
        """;
}
