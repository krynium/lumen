using System.Text;
using MyConsole.Profiles;
using MyConsole.Sessions;
using MyConsole.Terminal;

public class CommandJournalTests
{
    [Fact]
    public void Distinct_sessions_keep_output_and_only_opted_in_profiles_survive_restart()
    {
        var folder = Directory.CreateTempSubdirectory();
        var saved = new Profile("saved", "sh", []) { RetainCommandHistory = true };
        var transient = new Profile("transient", "sh", []);
        try
        {
            using (var journal = new CommandJournal(folder.FullName))
            {
                foreach (var profile in new[] { saved, transient })
                {
                    var emulator = new TerminalEmulator(80, 24);
                    var session = Guid.NewGuid();
                    emulator.CommandFinished += mark => journal.Record(session, profile, mark, emulator.LastCompletedCommand?.Output);
                    emulator.Feed(Encoding.UTF8.GetBytes("\e]133;A\a\e]133;C;cmd64=YnVpbGQ=;\aone failure\r\n\e]133;D;7\a"));
                    emulator.Feed("\e]133;A\a\e]133;C\atwo\r\n\e]133;D\a"u8);
                }
                Assert.Equal(4, journal.Recent.Count);
                Assert.Equal(2, journal.Recent.Select(x => x.SessionId).Distinct().Count());
                Assert.Equal("unknown", journal.Recent[0].Status);
                Assert.Contains("one failure", journal.Recent[1].Markdown());
            }
            using (var reopened = new CommandJournal(folder.FullName))
            {
                Assert.All(reopened.Recent, r => Assert.Equal(saved.Id, r.ProfileId));
                Assert.Equal(2, reopened.Recent.Count);
                reopened.ApplyRetention(new ProfileSet([transient], transient.Name));
            }
            using var cleared = new CommandJournal(folder.FullName);
            Assert.Empty(cleared.Recent);
        }
        finally { folder.Delete(true); }
    }
}
