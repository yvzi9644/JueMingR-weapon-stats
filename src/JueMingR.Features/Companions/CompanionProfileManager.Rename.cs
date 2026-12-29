using System;
using JueMingR.Platform.Companions;

namespace JueMingR.Features.Companions
{
    // The object is the command identity. A retired editor can drop its reference
    // without withdrawing accepted work or receiving another character's result.
    public sealed class CompanionRename
    {
        internal CompanionRename(string name) { Name = name; }
        public string Name { get; }
        public bool Completed { get; internal set; }
        public string Error { get; internal set; }
    }

    public sealed partial class CompanionProfileManager
    {
        public string RenameLock(Guid id) => entries.TryGetValue(id, out var entry) && entry.Rename != null
            ? entry.Rename.Error ?? "正在保存新名字。" : null;

        public string RenameBlock(CompanionProfile expected)
        {
            if (!CanCreate) return Loading ? "正在读取队友名单。" : "队友名单尚未完整读取。";
            if (expected == null || !TryFindManageable(expected.Id, out var entry) || !ReferenceEquals(entry.Profile, expected))
                return "队友档案已变化。";
            if (entry.Activation != 0) return "需要AI退出世界";
            if (entry.SaveError != null) return "保存失败，请先重试保存。";
            if (entry.SavedRevision != expected.Revision) return "正在保存队友档案。";
            return RenameLock(expected.Id);
        }

        public CompanionRename RequestRename(CompanionProfile expected, string text, Action<CompanionProfile> validateBody)
        {
            string block = RenameBlock(expected);
            if (block != null) throw new InvalidOperationException(block);
            string name = text?.Trim();
            if (name == expected.Name) return null;
            if (String.IsNullOrEmpty(name) || name.Length > 20) throw new ArgumentException("名字须为 1 至 20 个字符。");
            if (NameInUse(name, expected.Id)) throw new InvalidOperationException("已有同名队友，请换个名字。");
            var candidate = expected.Rename(name);
            validateBody(expected);
            validateBody(candidate);
            // Recheck after the native reader and before handing the immutable
            // snapshots to the serial worker. No ordinary save can coalesce this.
            block = RenameBlock(expected);
            if (block != null) throw new InvalidOperationException(block);
            if (NameInUse(name, expected.Id)) throw new InvalidOperationException("已有同名队友，请换个名字。");
            var command = new CompanionRename(name);
            var entry = entries[expected.Id];
            // A name-only edit must keep the original preference bytes even
            // when the game filtered a legacy selection on load. The archive
            // still verifies the complete previous snapshot and its backup.
            var source = entry.UnnormalizedSource;
            var stored = source == null ? candidate : source.Rename(name);
            entry.Rename = command;
            Enqueue(() =>
            {
                CompanionRenameResult? result = null;
                string error = null;
                try { result = archive.Rename(source ?? expected, stored); }
                catch (Exception e) { error = e.Message; }
                Complete(() =>
                {
                    if (entry.Rename != command || entry.Profile != expected) return;
                    command.Completed = true;
                    if (result == CompanionRenameResult.Saved || result == CompanionRenameResult.SavedProtected)
                    {
                        entry.Profile = candidate;
                        if (source != null) entry.UnnormalizedSource = stored;
                        entry.SavedRevision = candidate.Revision;
                        Refresh();
                    }
                    // A latched document cannot accept ordinary captures. Hold both
                    // names on an unknown outcome until the next clean roster load.
                    if (result == CompanionRenameResult.Unconfirmed) command.Error = "无法确认改名结果，请重启游戏后核对。";
                    else if (result == CompanionRenameResult.Protected) command.Error = "档案已受保护，未改名。请重启游戏后核对。";
                    else if (result == CompanionRenameResult.SavedProtected) command.Error = "名字已保存，档案已受保护，请重启游戏。";
                    else { command.Error = error; entry.Rename = null; }
                });
            });
            return command;
        }
    }
}
