using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using AudioSwitch.Host;
using AudioSwitch.Audio;
using AudioSwitch.Platform;
using AudioSwitch.UI;

namespace AudioSwitch.UnitTests
{
    /// <summary>
    /// Small dependency-free unit test runner (no NuGet / no test framework needed).
    /// Covers pure logic that used to be reachable only through integration smoke tests:
    /// hidden-device persistence/pruning, glyph mapping, volume percent clamping and the
    /// flyout view model's filtering / empty-section behaviour.
    ///
    /// Run via test.ps1; the process writes a report and returns 0 when all tests pass.
    /// </summary>
    internal static class Program
    {
        private static int _passed;
        private static int _failed;
        private static readonly StringBuilder Details = new StringBuilder();

        private static int Main(string[] args)
        {
            string reportPath = args.Length > 0 ? args[0] : null;

            Details.AppendLine("AudioSwitch 单元测试");
            Details.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Details.AppendLine();

            Run("DeviceVisibility: hide / case-insensitive / persistence / show all",
                TestVisibilityBasics);
            Run("DeviceVisibility: stale id pruning", TestVisibilityPruning);
            Run("DeviceVisibility: tolerant settings parsing", TestVisibilityParsing);
            Run("DeviceVisibility: empty/unknown enumeration never erases settings",
                TestVisibilityPruneFailSafe);
            Run("DeviceVisibility: Changed event fires", TestVisibilityEvents);
            Run("VolumeGlyphs: volume tiers and mute", TestVolumeGlyphs);
            Run("VolumeGlyphs: 0% hides auto-mute X unless user clicked mute",
                TestVolumeGlyphDisplay);
            Run("AudioVolumeState: percent clamping", TestVolumePercent);
            Run("FlyoutViewModel: filtering and restore", TestViewModelFiltering);
            Run("FlyoutViewModel: hide device via view model", TestViewModelHide);
            Run("AppVolumeViewModel: session list / volume / mute", TestAppVolumeViewModel);
            Run("DeviceSwitchResult: success / partial / failure classification",
                TestDeviceSwitchOutcomes);
            Run("FlyoutViewModel: async selection delegates once and skips fully-default device",
                TestViewModelAsyncSelection);
            Run("DeviceSwitchRolePolicy: excludes communications only when explicitly selected",
                TestRoleScopePolicy);
            Run("Endpoint polling: exponential retry delay is bounded", TestRetryPolicy);
            Run("Endpoint polling: meters slow down when silent and stay fast while hot",
                TestMeterPollingPolicy);
            Run("AudioNotificationClient: queues endpoint availability without affecting COM callbacks",
                TestNotificationAvailabilityCallback);
            Run("DefaultDeviceSwitchWorker: serialized transaction, role backoff and diagnostic journal",
                TestSwitchWorkerTransaction);
            Run("SingleInstance: message-window signalling across threads", TestSingleInstanceSignalling);
            Run("SingleInstance: early show request is buffered before subscription",
                TestSingleInstancePendingRequest);

            Details.AppendLine();
            Details.AppendLine("通过: " + _passed + "，失败: " + _failed);
            Details.AppendLine("结果: " + (_failed == 0 ? "通过" : "失败"));

            string report = Details.ToString();
            Console.WriteLine(report);
            if (!string.IsNullOrEmpty(reportPath))
            {
                File.WriteAllText(reportPath, report, new UTF8Encoding(false));
            }

            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Details.AppendLine("[PASS] " + name);
            }
            catch (Exception exception)
            {
                _failed++;
                Details.AppendLine("[FAIL] " + name + "：" + exception.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception(message + "（期望 " + expected + "，实际 " + actual + "）");
            }
        }

        // ------------------------------------------------------------------ tests

        private static void TestVisibilityBasics()
        {
            InMemorySettings settings = new InMemorySettings();
            NullLogger logger = new NullLogger();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, logger);

            Assert(!visibility.HasHiddenDevices, "初始不应有隐藏设备");
            Assert(!visibility.IsHidden(null), "null id 不应算隐藏");

            Assert(visibility.Hide("demo-playback-1"), "第一次隐藏应返回 true");
            Assert(!visibility.Hide("demo-playback-1"), "重复隐藏应返回 false");
            Assert(visibility.IsHidden("DEMO-PLAYBACK-1"), "设备 id 比较应忽略大小写");
            Assert(visibility.HasHiddenDevices, "隐藏后 HasHiddenDevices 应为 true");

            DeviceVisibilityService reloaded = new DeviceVisibilityService(settings, logger);
            Assert(reloaded.IsHidden("demo-playback-1"), "隐藏选择应持久化，重启/重建后仍隐藏");

            Assert(reloaded.ShowAll(), "ShowAll 应返回 true");
            Assert(!reloaded.HasHiddenDevices, "ShowAll 后不应再有隐藏设备");
            DeviceVisibilityService reloaded2 = new DeviceVisibilityService(settings, logger);
            Assert(!reloaded2.IsHidden("demo-playback-1"), "ShowAll 结果应持久化");
            Assert(!reloaded2.ShowAll(), "没有隐藏设备时 ShowAll 应返回 false");
        }

        private static void TestVisibilityPruning()
        {
            InMemorySettings settings = new InMemorySettings();
            NullLogger logger = new NullLogger();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, logger);

            visibility.Hide("dev-a");
            visibility.Hide("dev-b");
            visibility.Hide("dev-c");

            int removed = visibility.Prune(new[] { "dev-a", "dev-c" });
            AssertEqual(1, removed, "应清理 1 个失效记录");
            Assert(visibility.IsHidden("dev-a") && visibility.IsHidden("dev-c"), "仍存在的设备应保持隐藏");
            Assert(!visibility.IsHidden("dev-b"), "失效设备应被清理");

            DeviceVisibilityService reloaded = new DeviceVisibilityService(settings, logger);
            Assert(!reloaded.IsHidden("dev-b"), "清理结果应持久化");
            AssertEqual(0, visibility.Prune(new[] { "dev-a", "dev-c" }), "没有失效记录时 Prune 不应删除");
        }

        private static void TestVisibilityPruneFailSafe()
        {
            InMemorySettings settings = new InMemorySettings();
            NullLogger logger = new NullLogger();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, logger);
            visibility.Hide("dev-keep");

            // Simulates an audio-service enumeration failure / empty device list: the
            // user's hide preference must survive untouched.
            AssertEqual(0, visibility.Prune(null), "null 列表不应删除隐藏设置");
            AssertEqual(0, visibility.Prune(new string[0]), "空列表不应删除隐藏设置");
            Assert(visibility.IsHidden("dev-keep"), "失败兜底不能丢失隐藏设置");

            // A non-empty known list that genuinely misses the id is a real removal.
            AssertEqual(1, visibility.Prune(new[] { "dev-other" }), "非空列表应清理失效 id");
            Assert(!visibility.IsHidden("dev-keep"), "失效 id 应被清理");
        }

        private static void TestVisibilityParsing()
        {
            InMemorySettings settings = new InMemorySettings();
            settings.SetString("HiddenDevices", " ;DEMO-PLAYBACK-1;; demo-recording-2 ; ");
            NullLogger logger = new NullLogger();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, logger);

            Assert(visibility.IsHidden("demo-playback-1"), "应解析出 demo-playback-1");
            Assert(visibility.IsHidden("DEMO-RECORDING-2"), "应解析出 demo-recording-2");
            AssertEqual(2, CountHidden(visibility), "应忽略空项并去重");
        }

        private static void TestVisibilityEvents()
        {
            InMemorySettings settings = new InMemorySettings();
            NullLogger logger = new NullLogger();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, logger);
            int changed = 0;
            visibility.Changed += delegate { changed++; };

            visibility.Hide("dev-a");
            AssertEqual(1, changed, "Hide 应触发 Changed");
            visibility.Hide("dev-a");
            AssertEqual(1, changed, "重复 Hide 不应触发 Changed");
            visibility.Prune(new[] { "dev-other" });
            AssertEqual(2, changed, "Prune 删除记录应触发 Changed");
            visibility.Hide("dev-b");
            AssertEqual(3, changed, "再次隐藏应触发 Changed");
            visibility.ShowAll();
            AssertEqual(4, changed, "ShowAll 应触发 Changed");
        }

        private static void TestVolumeGlyphs()
        {
            AssertEqual(VolumeGlyphs.Muted, VolumeGlyphs.ForVolume(50, true), "静音图标");
            AssertEqual(VolumeGlyphs.Zero, VolumeGlyphs.ForVolume(0, false), "0% 图标");
            AssertEqual(VolumeGlyphs.Low, VolumeGlyphs.ForVolume(1, false), "1% 应为低音量");
            AssertEqual(VolumeGlyphs.Low, VolumeGlyphs.ForVolume(33, false), "33% 应为低音量");
            AssertEqual(VolumeGlyphs.Medium, VolumeGlyphs.ForVolume(34, false), "34% 应为中音量");
            AssertEqual(VolumeGlyphs.Medium, VolumeGlyphs.ForVolume(66, false), "66% 应为中音量");
            AssertEqual(VolumeGlyphs.High, VolumeGlyphs.ForVolume(67, false), "67% 应为高音量");
            AssertEqual(VolumeGlyphs.High, VolumeGlyphs.ForVolume(100, false), "100% 应为高音量");
            AssertEqual(VolumeGlyphs.High, VolumeGlyphs.ForVolume(150, false), "超出范围按高音量处理");
        }

        private static void TestVolumeGlyphDisplay()
        {
            // Windows may report muted=true at 0%: a plain speaker is expected unless the
            // user explicitly clicked the mute button.
            AssertEqual(VolumeGlyphs.Zero,
                VolumeGlyphs.GetDisplayGlyph(0, true, false), "0% 自动静音应显示普通喇叭");
            AssertEqual(VolumeGlyphs.Muted,
                VolumeGlyphs.GetDisplayGlyph(0, true, true), "0% 手动静音应显示喇叭+×");
            AssertEqual(VolumeGlyphs.Zero,
                VolumeGlyphs.GetDisplayGlyph(0, false, false), "0% 未静音应显示普通喇叭");
            AssertEqual(VolumeGlyphs.Muted,
                VolumeGlyphs.GetDisplayGlyph(50, true, false), "非 0% 的静音应显示喇叭+×");
            AssertEqual(VolumeGlyphs.Medium,
                VolumeGlyphs.GetDisplayGlyph(50, false, false), "非 0% 未静音显示声波");
        }

        private static void TestVolumePercent()
        {
            AssertEqual(0, new AudioVolumeState { Volume = 0f }.Percent, "0% 音量");
            AssertEqual(50, new AudioVolumeState { Volume = 0.5f }.Percent, "50% 音量");
            AssertEqual(66, new AudioVolumeState { Volume = 0.656f }.Percent, "四舍五入到 66%");
            AssertEqual(100, new AudioVolumeState { Volume = 1f }.Percent, "100% 音量");
            AssertEqual(0, new AudioVolumeState { Volume = -0.5f }.Percent, "负数向下限幅");
            AssertEqual(100, new AudioVolumeState { Volume = 1.5f }.Percent, "超出 1 向上限幅");
        }

        private static void TestViewModelFiltering()
        {
            FakeDeviceService audio = new FakeDeviceService();
            FakeVolumeService volume = new FakeVolumeService();
            InMemorySettings settings = new InMemorySettings();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, new NullLogger());
            FlyoutViewModel viewModel = new FlyoutViewModel(audio, volume, visibility);

            viewModel.Refresh();
            AssertEqual(2, viewModel.Sections.Count, "应有输出/输入两个分组");
            AssertEqual(2, viewModel.Sections[0].Items.Count, "输出分组应有 2 个设备");
            AssertEqual(2, viewModel.Sections[1].Items.Count, "输入分组应有 2 个设备");

            visibility.Hide("playback-b");
            viewModel.Refresh();
            AssertEqual(1, viewModel.Sections[0].Items.Count, "隐藏一个输出设备后应只剩 1 个");
            AssertEqual("playback-a", viewModel.Sections[0].Items[0].Id, "应保留未隐藏设备");

            visibility.Hide("playback-a");
            viewModel.Refresh();
            AssertEqual(0, viewModel.Sections[0].Items.Count, "输出分组应被清空");
            Assert(viewModel.Sections[0].EmptyText.Contains("已隐藏全部设备"), "全部隐藏时提示应说明如何恢复");

            Assert(viewModel.RestoreAllDevices(), "RestoreAllDevices 应返回 true");
            AssertEqual(2, viewModel.Sections[0].Items.Count, "恢复后输出分组应恢复 2 个设备");
        }

        private static void TestAppVolumeViewModel()
        {
            DemoAudioSessionService sessions = new DemoAudioSessionService();
            AppVolumeViewModel viewModel = new AppVolumeViewModel(sessions);
            viewModel.Refresh();

            AssertEqual(4, viewModel.Items.Count, "演示数据应有 4 个应用会话");
            Assert(viewModel.Items[0].IsSystemSounds, "系统声音应排在最前面");
            AssertEqual("系统声音", viewModel.Items[0].Name, "系统声音名称");
            AssertEqual("浏览器", viewModel.Items[1].Name, "第二个应用应为浏览器");

            AppVolumeItemViewModel browser = viewModel.Items[1];
            Assert(viewModel.TrySetVolume(browser, 0.33f), "设置应用音量应成功");
            Assert(viewModel.TrySetMute(browser, true), "设置应用静音应成功");
            viewModel.Refresh();
            AppVolumeItemViewModel refreshed = viewModel.Items[1];
            AssertEqual(33, refreshed.Percent, "应用音量应更新为 33%");
            Assert(refreshed.Muted, "应用静音状态应更新");
            Assert(!viewModel.TrySetVolume(null, 0.5f), "null 应用不应成功");

            float peak;
            Assert(viewModel.TryGetPeakValue(refreshed, out peak), "应用电平应可读取");
            Assert(peak > 0.3f, "浏览器示例电平应大于 0.3");
        }

        private static void TestDeviceSwitchOutcomes()
        {
            RoleSwitchResult consoleOk = new RoleSwitchResult(AudioRole.Console,
                "old", true, 0, 12.5, "headset", true);
            RoleSwitchResult multimediaFailed = new RoleSwitchResult(AudioRole.Multimedia,
                "old", true, unchecked((int)0x80004005), 30.0, "old", false);
            RoleSwitchResult communicationsSkipped = new RoleSwitchResult(AudioRole.Communications,
                "headset", false, 0, 0, "headset", true);

            DeviceSwitchResult success = new DeviceSwitchResult("s1", "headset", "耳机",
                AudioDataFlow.Playback, new[] { consoleOk, communicationsSkipped }, 20.0);
            AssertEqual(DeviceSwitchOutcome.Succeeded, success.Outcome, "全部回读一致应为成功");
            Assert(success.Succeeded, "成功结果应暴露 Succeeded");
            Assert(communicationsSkipped.WriteSucceeded, "已经指向目标而跳过的角色不应算失败");

            DeviceSwitchResult partial = new DeviceSwitchResult("s2", "headset", "耳机",
                AudioDataFlow.Playback, new[] { consoleOk, multimediaFailed, communicationsSkipped }, 50.0);
            AssertEqual(DeviceSwitchOutcome.Partial, partial.Outcome, "部分角色生效应为 Partial");
            AssertEqual(unchecked((int)0x80004005), partial.FindRole(AudioRole.Multimedia).HResult,
                "应保留每个角色各自的 HRESULT");
            Assert(!multimediaFailed.WriteSucceeded, "负 HRESULT 的写入应视为失败");

            RoleSwitchResult consoleFailed = new RoleSwitchResult(AudioRole.Console,
                "old-a", true, unchecked((int)0x80070005), 1.0, "old-a", false);
            RoleSwitchResult multimediaOld = new RoleSwitchResult(AudioRole.Multimedia,
                "old-b", true, 0, 1.0, "old-b", false);
            RoleSwitchResult communicationsOld = new RoleSwitchResult(AudioRole.Communications,
                "old-c", true, 0, 1.0, "old-c", false);
            DeviceSwitchResult failed = new DeviceSwitchResult("s3", "headset", "耳机",
                AudioDataFlow.Playback, new[] { consoleFailed, multimediaOld, communicationsOld }, 5.0);
            AssertEqual(DeviceSwitchOutcome.Failed, failed.Outcome, "全部回读不一致应为失败");
        }

        private static void TestViewModelAsyncSelection()
        {
            FakeDeviceService audio = new FakeDeviceService();
            InMemorySettings settings = new InMemorySettings();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, new NullLogger());
            FlyoutViewModel viewModel = new FlyoutViewModel(audio, new FakeVolumeService(), visibility);
            viewModel.Refresh();

            DeviceItemViewModel alreadyDefault = viewModel.Sections[0].Items[0];
            Assert(alreadyDefault.Endpoint.IsFullyDefault, "假数据中的当前默认设备应三角色一致");
            Assert(viewModel.SelectAsync(alreadyDefault).GetAwaiter().GetResult() == null,
                "已经完整默认的设备不应再次写入");
            AssertEqual(0, audio.SwitchCalls, "跳过时不应调用后台服务");

            DeviceItemViewModel target = viewModel.Sections[0].Items[1];
            DeviceSwitchResult result = viewModel.SelectAsync(target).GetAwaiter().GetResult();
            Assert(result != null && result.Succeeded, "异步选择应返回后台服务的完整结果");
            AssertEqual(1, audio.SwitchCalls, "一个目标只应提交一次切换");
            AssertEqual("playback-b", audio.RequestedDeviceId, "应传递目标端点 ID");
            AssertEqual(AudioDataFlow.Playback, audio.RequestedFlow, "应传递目标数据流");
            AssertEqual("耳机 B", audio.RequestedDeviceName, "日志和结果应保留可读设备名");
            AssertEqual(AudioRoleSelection.All, audio.RequestedRoles, "默认切换应覆盖三个角色");

            DeviceItemViewModel recordingTarget = viewModel.Sections[1].Items[1];
            DeviceSwitchResult scopedResult = viewModel.SelectAsync(recordingTarget,
                AudioRoleSelection.WithoutCommunications).GetAwaiter().GetResult();
            Assert(scopedResult != null && scopedResult.Succeeded, "限定范围切换也应返回结果");
            AssertEqual(AudioRoleSelection.WithoutCommunications, audio.RequestedRoles,
                "不改通信设备的选择应原样传到后台");
            viewModel.Refresh();
            AudioEndpoint scopedEndpoint = viewModel.Sections[1].Items[1].Endpoint;
            Assert(scopedEndpoint.IsDefaultFor(AudioRoleSelection.WithoutCommunications),
                "声音和媒体已指向目标时应视为所选范围已完成");
            Assert(!scopedEndpoint.IsFullyDefault && !scopedEndpoint.IsDefaultCommunications,
                "限定范围不应把通信角色一并改掉");
            Assert(viewModel.SelectAsync(viewModel.Sections[1].Items[1],
                AudioRoleSelection.WithoutCommunications).GetAwaiter().GetResult() == null,
                "所选范围已完成时不应再次写入");
        }

        private static void TestRoleScopePolicy()
        {
            InMemorySettings settings = new InMemorySettings();
            AssertEqual(AudioRoleSelection.All, DeviceSwitchRolePolicy.Read(settings),
                "未设置时默认沿用原来的三角色行为");
            AssertEqual(AudioRoleSelection.All, DeviceSwitchRolePolicy.Read(null),
                "缺少设置存储时也应安全回退到全部角色");

            settings.SetString(DeviceSwitchRolePolicy.SettingName,
                DeviceSwitchRolePolicy.ToSettingValue(AudioRoleSelection.WithoutCommunications));
            AssertEqual(AudioRoleSelection.WithoutCommunications, DeviceSwitchRolePolicy.Read(settings),
                "应持久化不改通信设备的选择");

            settings.SetString(DeviceSwitchRolePolicy.SettingName, "not-a-valid-value");
            AssertEqual(AudioRoleSelection.All, DeviceSwitchRolePolicy.Read(settings),
                "未知值应 fail-safe 回退到全部角色");
            Assert(DeviceSwitchRolePolicy.IsValid(AudioRoleSelection.All), "全部角色应有效");
            Assert(DeviceSwitchRolePolicy.IsValid(AudioRoleSelection.WithoutCommunications),
                "不改通信设备应有效");
            Assert(!DeviceSwitchRolePolicy.IsValid(AudioRoleSelection.Communications),
                "不能只切通信角色");
        }

        private static void TestRetryPolicy()
        {
            int[] expected = { 1000, 2000, 4000, 8000, 16000, 30000, 30000 };
            for (int i = 0; i < expected.Length; i++)
            {
                AssertEqual(expected[i], EndpointRetryPolicy.DelayMilliseconds(i),
                    "第 " + (i + 1) + " 次退避时长不符");
            }

            AssertEqual(1000, EndpointRetryPolicy.DelayMilliseconds(-5), "负失败数按首次失败处理");
        }

        private static void TestMeterPollingPolicy()
        {
            MeterPollingPolicy policy = new MeterPollingPolicy();
            long now = 100000000000L;
            long oneSecond = System.Diagnostics.Stopwatch.Frequency;

            AssertEqual(MeterPollingPolicy.IdleIntervalSeconds, policy.RegisterSample(0f, now),
                "从未检测到信号的端点应按空闲频率采样");
            AssertEqual(MeterPollingPolicy.FastIntervalSeconds, policy.RegisterSample(0.5f, now),
                "有信号时应升到快速采样");
            AssertEqual(MeterPollingPolicy.FastIntervalSeconds,
                policy.RegisterSample(0f, now + oneSecond),
                "信号消失后的保持期内仍应快速回落");
            AssertEqual(MeterPollingPolicy.IdleIntervalSeconds,
                policy.RegisterSample(0f, now + 2 * oneSecond),
                "保持期结束后静音端点应降到空闲频率");
            AssertEqual(MeterPollingPolicy.FastIntervalSeconds,
                policy.RegisterSample(MeterPollingPolicy.SignalThreshold, now + 3 * oneSecond),
                "达到信号阈值应立即恢复快速采样");
        }

        private static void TestNotificationAvailabilityCallback()
        {
            int changed = 0;
            string availableId = null;
            AudioNotificationClient client = new AudioNotificationClient(
                delegate { changed++; },
                delegate(string id) { availableId = id; });

            AssertEqual(0, client.OnDeviceRemoved("endpoint-1"), "移除通知应返回 S_OK");
            AssertEqual(1, changed, "原有设备变更回调应继续触发");
            AssertEqual("endpoint-1", availableId, "可用性回调应收到具体端点 ID");

            availableId = null;
            AudioNotificationClient availabilityOnly = new AudioNotificationClient(null,
                delegate(string id) { availableId = id; });
            AssertEqual(0, availabilityOnly.OnDeviceAdded("endpoint-2"),
                "只关心可用性时也应能注册通知");
            AssertEqual("endpoint-2", availableId, "新增设备也应通知缓存失效");

            AudioNotificationClient throwing = new AudioNotificationClient(null,
                delegate { throw new InvalidOperationException("expected test exception"); });
            AssertEqual(0, throwing.OnDeviceAdded("endpoint-3"),
                "回调异常不得越过 COM 通知边界");
        }

        private static void TestSwitchWorkerTransaction()
        {
            int accessDenied = unchecked((int)0x80070005);
            FakeSwitchBackend backend = new FakeSwitchBackend();
            backend.Defaults[AudioRole.Console] = "old";
            backend.Defaults[AudioRole.Multimedia] = "old";
            backend.Defaults[AudioRole.Communications] = "old";
            backend.Failures[AudioRole.Multimedia] = accessDenied;

            CapturingLogger logger = new CapturingLogger();
            DefaultDeviceSwitchWorker worker = new DefaultDeviceSwitchWorker(logger, delegate { return backend; });
            try
            {
                // Queue both requests back-to-back. The worker must finish the first
                // transaction before it starts the second, even though callers do not wait.
                Task<DeviceSwitchResult> firstTask = worker.SwitchAsync("headset", "耳机",
                    AudioDataFlow.Playback, AudioRoleSelection.All);
                Task<DeviceSwitchResult> secondTask = worker.SwitchAsync("speakers", "扬声器",
                    AudioDataFlow.Playback, AudioRoleSelection.WithoutCommunications);

                DeviceSwitchResult first = firstTask.GetAwaiter().GetResult();
                AssertEqual(DeviceSwitchOutcome.Partial, first.Outcome, "多媒体写入失败应报告部分成功");
                AssertEqual(3, first.Roles.Count, "默认范围应检查三个角色");
                Assert(first.FindRole(AudioRole.Console).Verified, "声音角色应已回读一致");
                Assert(!first.FindRole(AudioRole.Multimedia).Verified, "多媒体失败角色不应回读一致");
                AssertEqual(accessDenied, first.FindRole(AudioRole.Multimedia).HResult,
                    "日志与结果应保留真实 HRESULT");
                Assert(first.FindRole(AudioRole.Communications).Verified, "通信角色应独立继续并成功");
                AssertEqual(1, backend.MaximumConcurrentWrites, "工作线程必须串行执行切换");
                AssertEqual(1, backend.WaitCallsAtFirstSwitch, "有写入时应等待通知稳定再回读");

                DeviceSwitchResult second = secondTask.GetAwaiter().GetResult();
                AssertEqual(DeviceSwitchOutcome.Succeeded, second.Outcome,
                    "限定范围只评估声音与媒体两个角色");
                AssertEqual(2, second.Roles.Count, "不改通信设备时结果不应包含通信角色");
                AssertEqual("headset", backend.Defaults[AudioRole.Communications],
                    "第二次切换必须保留第一次之后的通信设备");
                AssertEqual("speakers", backend.Defaults[AudioRole.Console], "第二次应切换声音角色");
                AssertEqual("speakers", backend.Defaults[AudioRole.Multimedia], "第二次应切换媒体角色");
                AssertEqual(5, backend.Writes.Count, "两次切换应共写入五个角色");
                AssertEqual(AudioRole.Console, backend.Writes[3], "限定范围首先写声音角色");
                AssertEqual(AudioRole.Multimedia, backend.Writes[4], "限定范围只再写媒体角色");

                int waitsBeforeNoop = backend.WaitCalls;
                DeviceSwitchResult noOp = worker.SwitchAsync("speakers", "扬声器",
                    AudioDataFlow.Playback, AudioRoleSelection.WithoutCommunications).GetAwaiter().GetResult();
                Assert(noOp.Succeeded, "所选角色已指向目标时应直接成功");
                AssertEqual(5, backend.Writes.Count, "已到目标的数据不应重复写入");
                AssertEqual(waitsBeforeNoop, backend.WaitCalls, "没有写入时无需等待回读");

                List<string> lines = logger.Snapshot();
                AssertEqual(3, CountLinesContaining(lines, "switch.begin switch="), "每次事务应有一条 begin");
                AssertEqual(3, CountLinesContaining(lines, "switch.end switch="), "每次事务应有一条 end");
                AssertEqual(1, CountLinesContaining(lines, "status=Partial"), "部分成功应写入最终状态");
                AssertEqual(1, CountLinesContaining(lines, "hr=" + "0x" + accessDenied.ToString("X8")),
                    "每个角色的失败 HRESULT 应写入日志");
                AssertEqual(7, CountLinesContaining(lines, "switch.readback switch="),
                    "三个角色、限定范围和无写入事务都应有回读记录");
                Assert(logger.Errors.Count == 0, "负 HRESULT 是正常记录结果，不应被当成后台线程异常");
            }
            finally
            {
                worker.Dispose();
            }

            Assert(backend.Disposed, "后台工作线程退出时应在同一线程释放后端接口");
        }

        private static int CountLinesContaining(List<string> lines, string value)
        {
            int count = 0;
            foreach (string line in lines)
            {
                if (line.IndexOf(value, StringComparison.Ordinal) >= 0)
                {
                    count++;
                }
            }

            return count;
        }

        private static void TestSingleInstanceSignalling()
        {
            string suffix = Guid.NewGuid().ToString("N");
            string mutexName = @"Local\AudioSwitch.UnitTests.Mutex." + suffix;
            string eventName = @"Local\AudioSwitch.UnitTests.Event." + suffix;
            string windowTitle = "AudioSwitch.UnitTests." + suffix;

            Exception failure = null;
            bool primaryWasPrimary = false;
            bool secondaryWasSecondary = false;
            bool signalled = false;
            int received = 0;

            ManualResetEventSlim primaryReady = new ManualResetEventSlim(false);

            Thread primaryThread = new Thread(delegate()
            {
                try
                {
                    Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
                    using (SingleInstanceGuard guard = SingleInstanceGuard.TryAcquire(dispatcher,
                        mutexName, eventName, windowTitle))
                    {
                        primaryWasPrimary = guard.IsPrimary;
                        guard.ShowRequested += delegate { Interlocked.Increment(ref received); };
                        primaryReady.Set();

                        DispatcherFrame frame = new DispatcherFrame();
                        DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background,
                            dispatcher)
                        {
                            Interval = TimeSpan.FromMilliseconds(1200)
                        };
                        timer.Tick += delegate
                        {
                            timer.Stop();
                            frame.Continue = false;
                        };
                        timer.Start();
                        Dispatcher.PushFrame(frame);
                    }
                }
                catch (Exception exception)
                {
                    failure = exception;
                    primaryReady.Set();
                }
            });
            primaryThread.SetApartmentState(ApartmentState.STA);
            primaryThread.IsBackground = true;
            primaryThread.Start();

            if (!primaryReady.Wait(3000))
            {
                throw new Exception("主实例线程未在 3 秒内就绪");
            }

            Thread secondaryThread = new Thread(delegate()
            {
                try
                {
                    Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
                    using (SingleInstanceGuard guard = SingleInstanceGuard.TryAcquire(dispatcher,
                        mutexName, eventName, windowTitle))
                    {
                        secondaryWasSecondary = !guard.IsPrimary;
                        signalled = guard.SignalPrimary();
                    }
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            secondaryThread.SetApartmentState(ApartmentState.STA);
            secondaryThread.IsBackground = true;
            secondaryThread.Start();
            secondaryThread.Join(3000);
            primaryThread.Join(4000);

            if (failure != null)
            {
                throw new Exception("单实例测试异常：" + failure.Message);
            }

            Assert(primaryWasPrimary, "第一个实例应为主实例");
            Assert(secondaryWasSecondary, "第二个实例应识别出已有实例");
            Assert(signalled, "第二个实例应能向主实例发送显示请求");
            Assert(received > 0, "主实例应收到显示请求（message-only window）");
        }

        private static void TestSingleInstancePendingRequest()
        {
            string suffix = Guid.NewGuid().ToString("N");
            string mutexName = @"Local\AudioSwitch.UnitTests.PendingMutex." + suffix;
            string eventName = @"Local\AudioSwitch.UnitTests.PendingEvent." + suffix;
            string windowTitle = "AudioSwitch.UnitTests.Pending." + suffix;

            Exception failure = null;
            bool pendingAfterEarlySignal = false;
            bool secondConsumeWasEmpty = false;

            ManualResetEventSlim primaryReady = new ManualResetEventSlim(false);

            Thread primaryThread = new Thread(delegate()
            {
                try
                {
                    Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
                    using (SingleInstanceGuard guard = SingleInstanceGuard.TryAcquire(dispatcher,
                        mutexName, eventName, windowTitle))
                    {
                        primaryReady.Set();

                        // Do NOT subscribe to ShowRequested here: this is exactly the
                        // startup race window the buffering is meant to cover.
                        DispatcherFrame frame = new DispatcherFrame();
                        DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background,
                            dispatcher)
                        {
                            Interval = TimeSpan.FromMilliseconds(900)
                        };
                        timer.Tick += delegate
                        {
                            timer.Stop();
                            frame.Continue = false;
                        };
                        timer.Start();
                        Dispatcher.PushFrame(frame);

                        pendingAfterEarlySignal = guard.ConsumePendingShowRequest();
                        secondConsumeWasEmpty = !guard.ConsumePendingShowRequest();
                    }
                }
                catch (Exception exception)
                {
                    failure = exception;
                    primaryReady.Set();
                }
            });
            primaryThread.SetApartmentState(ApartmentState.STA);
            primaryThread.IsBackground = true;
            primaryThread.Start();

            if (!primaryReady.Wait(3000))
            {
                throw new Exception("主实例线程未在 3 秒内就绪");
            }

            Thread.Sleep(100);
            Thread secondaryThread = new Thread(delegate()
            {
                try
                {
                    Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
                    using (SingleInstanceGuard guard = SingleInstanceGuard.TryAcquire(dispatcher,
                        mutexName, eventName, windowTitle))
                    {
                        guard.SignalPrimary();
                    }
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            secondaryThread.SetApartmentState(ApartmentState.STA);
            secondaryThread.IsBackground = true;
            secondaryThread.Start();
            secondaryThread.Join(3000);

            primaryThread.Join(4000);

            if (failure != null)
            {
                throw new Exception("单实例缓冲测试异常：" + failure.Message);
            }

            Assert(pendingAfterEarlySignal, "启动早到的显示请求应被缓冲并在订阅/启动后取回");
            Assert(secondConsumeWasEmpty, "缓冲请求应只能被消费一次");
        }

        private static void TestViewModelHide()
        {
            FakeDeviceService audio = new FakeDeviceService();
            FakeVolumeService volume = new FakeVolumeService();
            InMemorySettings settings = new InMemorySettings();
            DeviceVisibilityService visibility = new DeviceVisibilityService(settings, new NullLogger());
            FlyoutViewModel viewModel = new FlyoutViewModel(audio, volume, visibility);
            viewModel.Refresh();

            DeviceItemViewModel first = viewModel.Sections[1].Items[0];
            Assert(viewModel.HideDevice(first), "HideDevice 应成功");
            AssertEqual(1, viewModel.Sections[1].Items.Count, "输入分组应少一个设备");
            Assert(!viewModel.HideDevice(first), "重复隐藏同一设备应返回 false");
        }

        private static int CountHidden(DeviceVisibilityService visibility)
        {
            int count = 0;
            foreach (string id in new[] { "demo-playback-1", "demo-recording-2" })
            {
                if (visibility.IsHidden(id))
                {
                    count++;
                }
            }

            return count;
        }
    }

    internal sealed class InMemorySettings : IAppSettings
    {
        private readonly Dictionary<string, bool> _flags =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _strings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool GetFlag(string name, bool defaultValue)
        {
            bool value;
            return _flags.TryGetValue(name, out value) ? value : defaultValue;
        }

        public void SetFlag(string name, bool value)
        {
            _flags[name] = value;
        }

        public string GetString(string name, string defaultValue)
        {
            string value;
            return _strings.TryGetValue(name, out value) ? value : defaultValue;
        }

        public void SetString(string name, string value)
        {
            _strings[name] = value;
        }
    }

    internal sealed class NullLogger : ILogger
    {
        public string LogFilePath
        {
            get { return null; }
        }

        public void Info(string message)
        {
        }

        public void Error(string message, Exception exception = null)
        {
        }
    }

    internal sealed class CapturingLogger : ILogger
    {
        private readonly object _sync = new object();
        private readonly List<string> _info = new List<string>();
        private readonly List<string> _errors = new List<string>();

        public string LogFilePath
        {
            get { return null; }
        }

        public List<string> Errors
        {
            get
            {
                lock (_sync)
                {
                    return new List<string>(_errors);
                }
            }
        }

        public void Info(string message)
        {
            lock (_sync)
            {
                _info.Add(message ?? string.Empty);
            }
        }

        public void Error(string message, Exception exception = null)
        {
            lock (_sync)
            {
                _errors.Add((message ?? string.Empty) + (exception == null ? string.Empty : exception.ToString()));
            }
        }

        public List<string> Snapshot()
        {
            lock (_sync)
            {
                return new List<string>(_info);
            }
        }
    }

    internal sealed class FakeSwitchBackend : IDefaultDeviceSwitchBackend
    {
        private readonly object _sync = new object();
        private int _activeWrites;
        private int _maximumConcurrentWrites;
        private int _waitCalls;
        private bool _disposed;

        public readonly Dictionary<AudioRole, string> Defaults = new Dictionary<AudioRole, string>();

        public readonly Dictionary<AudioRole, int> Failures = new Dictionary<AudioRole, int>();

        public readonly List<AudioRole> Writes = new List<AudioRole>();

        public int MaximumConcurrentWrites
        {
            get { return Interlocked.CompareExchange(ref _maximumConcurrentWrites, 0, 0); }
        }

        public int WaitCalls
        {
            get { return Interlocked.CompareExchange(ref _waitCalls, 0, 0); }
        }

        public int WaitCallsAtFirstSwitch { get; private set; }

        public bool Disposed
        {
            get { return _disposed; }
        }

        public string GetDefaultEndpointId(AudioDataFlow flow, AudioRole role)
        {
            lock (_sync)
            {
                string id;
                return Defaults.TryGetValue(role, out id) ? id : null;
            }
        }

        public int SetDefaultEndpoint(string deviceId, AudioRole role)
        {
            int active = Interlocked.Increment(ref _activeWrites);
            try
            {
                lock (_sync)
                {
                    if (active > _maximumConcurrentWrites)
                    {
                        _maximumConcurrentWrites = active;
                    }
                }

                // Gives an incorrectly concurrent implementation a chance to overlap.
                Thread.Sleep(15);

                lock (_sync)
                {
                    Writes.Add(role);
                    int hr;
                    if (Failures.TryGetValue(role, out hr))
                    {
                        Failures.Remove(role);
                        return hr;
                    }

                    Defaults[role] = deviceId;
                    return 0;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeWrites);
            }
        }

        public void WaitBeforeReadback(int milliseconds)
        {
            int count = Interlocked.Increment(ref _waitCalls);
            if (count == 1)
            {
                WaitCallsAtFirstSwitch = 1;
            }
        }

        public void Dispose()
        {
            _disposed = true;
        }
    }

    internal sealed class FakeDeviceService : IAudioDeviceService
    {
        private readonly List<AudioEndpoint> _endpoints = new List<AudioEndpoint>
        {
            new AudioEndpoint { Id = "playback-a", Name = "扬声器 A", Flow = AudioDataFlow.Playback,
                IsDefaultConsole = true, IsDefaultMultimedia = true, IsDefaultCommunications = true },
            new AudioEndpoint { Id = "playback-b", Name = "耳机 B", Flow = AudioDataFlow.Playback },
            new AudioEndpoint { Id = "recording-a", Name = "麦克风 A", Flow = AudioDataFlow.Recording,
                IsDefaultConsole = true, IsDefaultMultimedia = true, IsDefaultCommunications = true },
            new AudioEndpoint { Id = "recording-b", Name = "麦克风 B", Flow = AudioDataFlow.Recording }
        };

        public int SwitchCalls { get; private set; }

        public string RequestedDeviceId { get; private set; }

        public AudioDataFlow RequestedFlow { get; private set; }

        public string RequestedDeviceName { get; private set; }

        public AudioRoleSelection RequestedRoles { get; private set; }

        public event EventHandler DevicesChanged
        {
            add { }
            remove { }
        }

        public IList<AudioEndpoint> GetEndpoints()
        {
            return new List<AudioEndpoint>(_endpoints);
        }

        public IList<string> GetKnownDeviceIds()
        {
            List<string> ids = new List<string>();
            foreach (AudioEndpoint endpoint in _endpoints)
            {
                ids.Add(endpoint.Id);
            }

            return ids;
        }

        public string GetDefaultEndpointId(AudioDataFlow flow)
        {
            foreach (AudioEndpoint endpoint in _endpoints)
            {
                if (endpoint.Flow == flow && endpoint.IsDefault)
                {
                    return endpoint.Id;
                }
            }

            return null;
        }

        public Task<DeviceSwitchResult> SetDefaultDeviceAsync(string deviceId, AudioDataFlow flow,
            string deviceName, AudioRoleSelection roles)
        {
            SwitchCalls++;
            RequestedDeviceId = deviceId;
            RequestedFlow = flow;
            RequestedDeviceName = deviceName;
            RequestedRoles = roles;
            string previous = GetDefaultEndpointId(flow);
            foreach (AudioEndpoint endpoint in _endpoints)
            {
                if (endpoint.Flow != flow)
                {
                    continue;
                }

                bool target = endpoint.Id == deviceId;
                if ((roles & AudioRoleSelection.Console) != 0)
                {
                    endpoint.IsDefaultConsole = target;
                }
                if ((roles & AudioRoleSelection.Multimedia) != 0)
                {
                    endpoint.IsDefaultMultimedia = target;
                }
                if ((roles & AudioRoleSelection.Communications) != 0)
                {
                    endpoint.IsDefaultCommunications = target;
                }
            }

            List<RoleSwitchResult> results = new List<RoleSwitchResult>();
            if ((roles & AudioRoleSelection.Console) != 0)
            {
                results.Add(new RoleSwitchResult(AudioRole.Console, previous, previous != deviceId, 0, 1.0, deviceId, true));
            }
            if ((roles & AudioRoleSelection.Multimedia) != 0)
            {
                results.Add(new RoleSwitchResult(AudioRole.Multimedia, previous, previous != deviceId, 0, 1.0, deviceId, true));
            }
            if ((roles & AudioRoleSelection.Communications) != 0)
            {
                results.Add(new RoleSwitchResult(AudioRole.Communications, previous, previous != deviceId, 0, 1.0, deviceId, true));
            }
            return Task.FromResult(new DeviceSwitchResult("test", deviceId, deviceName, flow, results, 3.0));
        }

        public void Dispose()
        {
        }
    }

    internal sealed class FakeVolumeService : IAudioVolumeService
    {
        public event EventHandler<AudioVolumeChangedEventArgs> VolumeChanged
        {
            add { }
            remove { }
        }

        public bool TryGetState(string deviceId, out AudioVolumeState state)
        {
            state = new AudioVolumeState { Volume = 0.5f };
            return true;
        }

        public bool TrySetVolume(string deviceId, float volume)
        {
            return true;
        }

        public bool TrySetMute(string deviceId, bool muted)
        {
            return true;
        }

        public bool TryGetPeakValue(string deviceId, out float peak)
        {
            peak = 0f;
            return true;
        }

        public void Dispose()
        {
        }
    }
}
