using System.Text;
using MyConsole.Terminal;

namespace MyConsole.Terminal.Tests;

public class KeyEncoderTests
{
    private static string Enc(TermKey key, KeyMods mods = KeyMods.None, bool appCursor = false) =>
        Encoding.UTF8.GetString(KeyEncoder.Encode(key, mods, appCursor));

    [Fact] public void Arrows_normal() => Assert.Equal("\e[A", Enc(TermKey.Up));
    [Fact] public void Arrows_application_mode() => Assert.Equal("\eOA", Enc(TermKey.Up, appCursor: true));
    [Fact] public void Arrow_with_ctrl_uses_modifier_form() => Assert.Equal("\e[1;5C", Enc(TermKey.Right, KeyMods.Ctrl));
    [Fact] public void Enter_is_carriage_return() => Assert.Equal("\r", Enc(TermKey.Enter));
    [Fact] public void Backspace_is_del() => Assert.Equal("\x7f", Enc(TermKey.Backspace));
    [Fact] public void Tab_and_shift_tab() { Assert.Equal("\t", Enc(TermKey.Tab)); Assert.Equal("\e[Z", Enc(TermKey.Tab, KeyMods.Shift)); }
    [Fact] public void Home_end_pgup_delete() { Assert.Equal("\e[H", Enc(TermKey.Home)); Assert.Equal("\e[F", Enc(TermKey.End)); Assert.Equal("\e[5~", Enc(TermKey.PageUp)); Assert.Equal("\e[3~", Enc(TermKey.Delete)); }
    [Fact] public void Function_keys() { Assert.Equal("\eOP", Enc(TermKey.F1)); Assert.Equal("\e[15~", Enc(TermKey.F5)); Assert.Equal("\e[24~", Enc(TermKey.F12)); }
    [Fact] public void Ctrl_letters() { Assert.Equal("\x03", Encoding.UTF8.GetString(KeyEncoder.EncodeText("c", KeyMods.Ctrl))); Assert.Equal("\x01", Encoding.UTF8.GetString(KeyEncoder.EncodeText("a", KeyMods.Ctrl))); }
    [Fact] public void Alt_prefixes_escape() => Assert.Equal("\ex", Encoding.UTF8.GetString(KeyEncoder.EncodeText("x", KeyMods.Alt)));
    [Fact] public void Plain_text_is_utf8() => Assert.Equal("é", Encoding.UTF8.GetString(KeyEncoder.EncodeText("é", KeyMods.None)));
}
