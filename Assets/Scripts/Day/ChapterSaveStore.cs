using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace MarblesECS
{
    [Serializable]
    internal sealed class ChapterSaveData
    {
        internal const int CurrentVersion = 2;
        internal const string Morning = "Morning";
        internal const string ReplayMorning = "ReplayMorning";
        internal const string Completed = "ChapterCompleted";

        [Serializable]
        internal struct DayClear
        {
            public string dayId;
            public long companyScripAwarded;
        }

        public int version = CurrentVersion;
        public int revision;
        public string sequenceId;
        public string dayId;
        public string recoveryEntry = Morning;
        public long companyScripBalance;
        public uint runSeed;
        public uint randomState;
        public bool formalEmployee;
        public bool chapterTwoUnlocked;
        public uint[] purchasedDeviceIds = Array.Empty<uint>();
        public uint[] fixedDeviceIds = Array.Empty<uint>();
        public string[] unlockedProductionToolIds = Array.Empty<string>();
        // Each record is both a clear and its claimed reward, including zero-value rewards.
        public DayClear[] clears = Array.Empty<DayClear>();

        internal ChapterSaveData WithPurchase(uint id, long price)
        {
            var updated = NextRevision();
            updated.companyScripBalance -= price;
            updated.purchasedDeviceIds = purchasedDeviceIds.Append(id).ToArray();
            return updated;
        }

        internal ChapterSaveData WithProductionToolPurchase(string id, long price)
        {
            var updated = NextRevision();
            updated.companyScripBalance -= price;
            updated.unlockedProductionToolIds = unlockedProductionToolIds.Append(id).ToArray();
            return updated;
        }

        internal ChapterSaveData WithMorning(string targetId, uint random)
        {
            var updated = NextRevision();
            updated.dayId = targetId;
            updated.recoveryEntry = formalEmployee || clears.Any(clear => clear.dayId == targetId)
                ? ReplayMorning : Morning;
            updated.randomState = random;
            return updated;
        }

        internal ChapterSaveData WithDeviceGrants(IEnumerable<uint> ids)
        {
            var updated = NextRevision();
            updated.fixedDeviceIds = fixedDeviceIds.Union(ids.Except(purchasedDeviceIds)).ToArray();
            return updated;
        }

        internal ChapterSaveData WithClear(DayDefinition day, DayDefinition nextDay, uint random,
            IEnumerable<uint> fixedUnlocks)
        {
            var updated = WithDeviceGrants(fixedUnlocks);
            if (!clears.Any(clear => clear.dayId == day.DayId))
            {
                updated.companyScripBalance = MarbleRules.AddScore(companyScripBalance, day.ClearCompanyScripReward,
                    CampaignWalletSystem.MaxBalance);
                updated.clears = clears.Append(new DayClear
                {
                    dayId = day.DayId,
                    companyScripAwarded = updated.companyScripBalance - companyScripBalance
                }).ToArray();
            }
            updated.dayId = nextDay?.DayId ?? day.DayId;
            updated.recoveryEntry = nextDay == null ? Completed : formalEmployee ? ReplayMorning : Morning;
            if (nextDay == null && day.EmployeeQualificationOnClear)
                updated.formalEmployee = updated.chapterTwoUnlocked = true;
            updated.randomState = random;
            return updated;
        }

        private ChapterSaveData NextRevision()
        {
            var updated = (ChapterSaveData)MemberwiseClone();
            updated.version = CurrentVersion;
            updated.revision = checked(revision + 1);
            return updated;
        }

        internal static ChapterSaveData Read(string json, string path)
        {
            var record = ConfigJson.Read(json, path);
            int version = record.Int("version");
            if (version != 1 && version != CurrentVersion) throw record.Error($"version {version} (expected 1 or {CurrentVersion})");
            var save = new ChapterSaveData
            {
                version = version,
                revision = record.Int("revision"),
                sequenceId = record.String("sequenceId"),
                dayId = record.String("dayId"),
                recoveryEntry = record.String("recoveryEntry"),
                companyScripBalance = ReadInteger(record, "companyScripBalance", CampaignWalletSystem.MaxBalance),
                runSeed = (uint)ReadInteger(record, "runSeed", uint.MaxValue),
                randomState = (uint)ReadInteger(record, "randomState", uint.MaxValue),
                purchasedDeviceIds = ReadIds(record, "purchasedDeviceIds"),
                fixedDeviceIds = ReadIds(record, "fixedDeviceIds"),
                unlockedProductionToolIds = ReadProductionToolIds(record)
            };
            if (save.revision < 1 || string.IsNullOrWhiteSpace(save.sequenceId) || string.IsNullOrWhiteSpace(save.dayId))
                throw record.Error("revision / sequenceId / dayId");
            if (save.purchasedDeviceIds.Intersect(save.fixedDeviceIds).Any()) throw record.Error("duplicate device grant");

            var clears = record.Array("clears");
            save.clears = new DayClear[clears.Count];
            var clearedDays = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < clears.Count; i++)
            {
                var clear = ConfigFields.From(clears[i], $"{path}/clears[{i}]");
                string id = clear.String("dayId");
                if (string.IsNullOrWhiteSpace(id) || !clearedDays.Add(id)) throw clear.Error("dayId");
                save.clears[i] = new DayClear
                {
                    dayId = id,
                    companyScripAwarded = ReadInteger(clear, "companyScripAwarded", CampaignWalletSystem.MaxBalance)
                };
            }
            bool replay = save.recoveryEntry == ReplayMorning && version == CurrentVersion;
            if (!replay && ((save.recoveryEntry != Morning && save.recoveryEntry != Completed) ||
                (save.recoveryEntry == Completed) != clearedDays.Contains(save.dayId))) throw record.Error("recoveryEntry");
            if (version == CurrentVersion)
            {
                if (!record.Has("formalEmployee") || !record.Has("chapterTwoUnlocked"))
                    throw record.Error("formalEmployee / chapterTwoUnlocked");
                save.formalEmployee = record.Bool("formalEmployee", false);
                save.chapterTwoUnlocked = record.Bool("chapterTwoUnlocked", false);
                if (replay && !save.formalEmployee && !clearedDays.Contains(save.dayId)) throw record.Error("recoveryEntry");
                if (save.formalEmployee != save.chapterTwoUnlocked || (save.formalEmployee && save.recoveryEntry != Completed && !replay))
                    throw record.Error("formalEmployee / chapterTwoUnlocked (requires a completed chapter)");
            }
            return save;
        }

        private static long ReadInteger(ConfigFields record, string field, long max)
        {
            double number = record.Number(field);
            if (number < 0 || number > max || number != Math.Truncate(number)) throw record.Error(field);
            return (long)number;
        }

        private static uint[] ReadIds(ConfigFields record, string field)
        {
            var values = record.Array(field);
            var ids = new uint[values.Count];
            var seen = new HashSet<uint>();
            for (int i = 0; i < values.Count; i++)
            {
                if (!(values[i] is double number) || number < 1 || number > uint.MaxValue || number != Math.Truncate(number) ||
                    !seen.Add((uint)number)) throw record.Error($"{field}[{i}]");
                ids[i] = (uint)number;
            }
            return ids;
        }

        private static string[] ReadProductionToolIds(ConfigFields record)
        {
            const string field = "unlockedProductionToolIds";
            var values = record.Array(field, optional: true);
            var ids = new string[values.Count];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < values.Count; i++)
            {
                if (!(values[i] is string id) || string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    throw record.Error($"{field}[{i}]");
                ids[i] = id;
            }
            return ids;
        }
    }

    internal sealed class ChapterSaveStore
    {
        internal string FilePath { get; }

        internal ChapterSaveStore(string path) => FilePath = Path.GetFullPath(path);

        internal static ChapterSaveStore ForSequence(string sequenceId)
        {
            string prefix = "chapter-";
            string key = sequenceId;
            if (!sequenceId.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
            {
                using var hash = SHA256.Create();
                prefix = "sequence-";
                key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(sequenceId))).Replace("-", "");
            }
            return new ChapterSaveStore(Path.Combine(Application.persistentDataPath, "Chapters", prefix + key + ".json"));
        }

        internal bool TryLoad(string sequenceId, out ChapterSaveData save, out string error)
        {
            try
            {
                save = Read();
                if (save != null && save.sequenceId != sequenceId)
                    throw new ArgumentException($"Expected sequenceId '{sequenceId}'.");
                error = null;
                return true;
            }
            catch (Exception failure) when (IsSaveError(failure))
            {
                save = null;
                error = $"无法读取章节存档（{FilePath}）。{failure.Message}";
                return false;
            }
        }

        internal bool TryCommit(ChapterSaveData previous, ChapterSaveData updated, out string error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                // Serialize writers and reject stale sessions before staging a new revision.
                using var writeLock = new FileStream(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
                var onDisk = Read();
                if ((onDisk?.revision ?? 0) != previous.revision || (onDisk != null && onDisk.sequenceId != previous.sequenceId))
                {
                    error = "章节存档已在另一个会话中更新。请重新进入章节。";
                    return false;
                }

                string stagedPath = FilePath + ".tmp";
                try
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(updated, prettyPrint: true));
                    using (var staged = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        staged.Write(bytes, 0, bytes.Length);
                        staged.Flush(flushToDisk: true);
                    }
                    if (onDisk == null) File.Move(stagedPath, FilePath);
                    else File.Replace(stagedPath, FilePath, null);
                }
                finally
                {
                    try { File.Delete(stagedPath); }
                    catch (Exception failure) when (IsSaveError(failure)) { /* An unfinished stage is ignored on load. */ }
                }
                error = null;
                return true;
            }
            catch (Exception failure) when (IsSaveError(failure))
            {
                error = $"章节存档写入失败，请重试。{failure.Message}";
                return false;
            }
        }

        private ChapterSaveData Read()
        {
            try { return ChapterSaveData.Read(File.ReadAllText(FilePath), FilePath); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static bool IsSaveError(Exception error) => error is IOException || error is UnauthorizedAccessException ||
            error is ArgumentException || error is SecurityException || error is NotSupportedException;
    }
}
