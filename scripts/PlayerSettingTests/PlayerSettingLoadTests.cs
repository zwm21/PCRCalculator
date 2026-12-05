using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using PCRCaculator;
using UnityEngine;

namespace PlayerSettingTests
{
    [TestFixture]
    public sealed class PlayerSettingLoadTests
    {
        private string tempRoot;
        private string originalStreamingAssetsPath;
        private FieldInfo streamingAssetsPathField;
        private FieldInfo saveManagerCacheField;
        private MainManager manager;
        private BaseBackManager baseBackManager;

        [SetUp]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "pcrcalc-player-setting-test-" + Guid.NewGuid().ToString("N"));
            string streamingAssetsPath = Path.Combine(tempRoot, "Data", "StreamingAssets");
            Directory.CreateDirectory(streamingAssetsPath);

            streamingAssetsPathField = typeof(Application).GetField("streamingAssetsPath", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(streamingAssetsPathField, Is.Not.Null, "UnityEngine.Application 测试替身缺少 streamingAssetsPath 字段");
            originalStreamingAssetsPath = (string)streamingAssetsPathField.GetValue(null);
            streamingAssetsPathField.SetValue(null, streamingAssetsPath);

            saveManagerCacheField = typeof(SaveManager).GetField("objDict", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(saveManagerCacheField, Is.Not.Null, "SaveManager 缺少可重置的存档缓存");
            saveManagerCacheField.SetValue(null, null);

            manager = new MainManager();
            manager.databaseCache.playerProcessLimit = 110;
            manager.databaseCache.playerLevelLimit = 391;
            manager.databaseCache.uniqueEqLevelLimit = 370;
            baseBackManager = new BaseBackManager();
            BaseBackManager.Instance = baseBackManager;
        }

        [TearDown]
        public void TearDown()
        {
            BaseBackManager.Instance = null;
            streamingAssetsPathField?.SetValue(null, originalStreamingAssetsPath);
            saveManagerCacheField?.SetValue(null, null);
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }

        [Test]
        public void LoadPlayerSettings_PreservesSavedLimitsAndProgression()
        {
            WriteSettings(new PlayerSetting
            {
                playerLevel = 300,
                playerProcess = 80,
                maxUniqueEqLv = 300,
            });

            manager.LoadPlayerSettings();

            Assert.That(manager.PlayerSetting.playerLevel, Is.EqualTo(300));
            Assert.That(manager.PlayerSetting.playerProcess, Is.EqualTo(80));
            Assert.That(manager.PlayerSetting.maxUniqueEqLv, Is.EqualTo(300));
        }

        [Test]
        public void LoadPlayerSettings_InitializesMissingLimitsFromDatabase()
        {
            WriteSettings(new PlayerSetting());

            manager.LoadPlayerSettings();

            Assert.That(manager.PlayerSetting.playerLevel, Is.EqualTo(391));
            Assert.That(manager.PlayerSetting.playerProcess, Is.EqualTo(110));
            Assert.That(manager.PlayerSetting.maxUniqueEqLv, Is.EqualTo(370));
        }

        [Test]
        public void LoadPlayerSettings_ClampsSavedLimitsToCurrentDatabase()
        {
            WriteSettings(new PlayerSetting
            {
                playerLevel = 999,
                playerProcess = 999,
                maxUniqueEqLv = 999,
            });

            manager.LoadPlayerSettings();

            Assert.That(manager.PlayerSetting.playerLevel, Is.EqualTo(391));
            Assert.That(manager.PlayerSetting.playerProcess, Is.EqualTo(110));
            Assert.That(manager.PlayerSetting.maxUniqueEqLv, Is.EqualTo(370));
        }

        [Test]
        public void ReLoadPlayerSetting_PreservesSavedLimitsAndProgression()
        {
            WriteSettings(new PlayerSetting
            {
                playerLevel = 280,
                playerProcess = 75,
                maxUniqueEqLv = 290,
            });

            manager.ReLoadPlayerSetting();

            Assert.That(manager.PlayerSetting.playerLevel, Is.EqualTo(280));
            Assert.That(manager.PlayerSetting.playerProcess, Is.EqualTo(75));
            Assert.That(manager.PlayerSetting.maxUniqueEqLv, Is.EqualTo(290));
        }

        private void WriteSettings(PlayerSetting settings)
        {
            string savePath = Path.Combine(tempRoot, "存档.json");
            var savedObjects = new Dictionary<string, string>
            {
                [typeof(PlayerSetting).FullName] = JsonConvert.SerializeObject(settings),
            };
            File.WriteAllText(savePath, JsonConvert.SerializeObject(savedObjects));
            saveManagerCacheField.SetValue(null, null);
        }
    }
}
