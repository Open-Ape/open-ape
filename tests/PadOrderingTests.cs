namespace OpenApe.Tests;

public sealed partial class ModPageTests
{
    static Controller Pro(params string[] buttons) =>
        Xbox() with { Id = "pro", Connection = "usb", Model = "switch2", Buttons = buttons };

    static Controller Sony(params string[] buttons) =>
        Xbox() with { Id = "sony", Connection = "usb", Model = "dualsense", Buttons = buttons };

    // Use the wire format so dropping the optional history in the decoder fails the test.
    static Controller[] ShortBack(int? native, int? translated, bool held)
    {
        string pro = native is null ? "" : $",\"circle_down_ms\":{native}";
        string xbox = translated is null ? "" : $",\"cross_down_ms\":{translated}";
        return ControllerReport.Read($$"""
            {"controllers":[
              {"id":"xbox:1","name":"Xbox","model":"xbox","connection":"other","same_as":"","steam":true,
               "buttons":{{(held ? "[\"cross\"]" : "[]")}},"left":[128,128],"right":[128,128],"l2":0,"r2":0{{xbox}}},
              {"id":"pro","name":"Pro","model":"switch2","connection":"usb","same_as":"",
               "buttons":[],"left":[128,128],"right":[128,128],"l2":0,"r2":0{{pro}}}
            ]}
            """);
    }

    [TestMethod]
    public void ABackBetweenReportsCannotTrustAnotherProfile()
    {
        string backup = Directory.CreateDirectory(Path.Combine(home, "backup")).FullName;
        new PortSettings(Path.Combine(backup, TinyPort.SettingsName), null).Set("allowed code", "moon-jump", new string('f', 64));
        Install(Answer(state: "asks"));
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            await hand.Sees("Ready to play.");
            await hand.Card.Mods.Pending;
            hand.Follow("Settings");
            hand.Card.SettingsPage.TakeFolder(backup);
            await hand.Sees("Trust these settings?", "Trust these settings", "Cancel");
            var trust = hand.Button("Trust these settings");
            trust.Focus();
            Assert.AreSame(trust, hand.Focused);
            void Poll(long ms, Controller[] report)
            {
                window.Pads.Local = () => report;
                window.Pads.Tick(ms);
            }
            Poll(0, ShortBack(null, null, false));
            Poll(17, ShortBack(7, null, false));
            Poll(34, ShortBack(7, 34, true));
            Poll(51, ShortBack(7, 34, false));
            Poll(101, ShortBack(7, 34, false));
            Assert.AreSame(trust, hand.Focused);
            Assert.AreEqual(Player, hand.Card.Port.PlayerFolder);
            Assert.IsNull(hand.Card.Port.PlayerSettings.Get("allowed code", "moon-jump"));
            hand.Press("Cancel");
            await hand.Sees("Your saves and settings stay as they were.");
        });
    }

    [TestMethod]
    [DataRow(7, 34, false)]
    [DataRow(34, 7, false)]
    [DataRow(7, 57, true)]
    public void OnlyOneTimelyCopyOfAMissedTapIsIgnored(int native, int translated, bool independent)
    {
        var input = new PadButtons();
        input.Read(ShortBack(null, null, false), 0);
        bool first = native < translated;
        Assert.IsNull(input.Read(ShortBack(first ? native : null, first ? null : translated, !first), 17));
        Assert.IsNull(input.Read(ShortBack(native, translated, first), 34));
        Assert.IsNull(input.Read(ShortBack(native, translated, false), 40));
        int next = Math.Max(native, translated) + 10;
        Assert.IsNull(input.Read(ShortBack(native, next, true), 44));
        Assert.IsNull(input.Read(ShortBack(native, next, false), 49));
        Assert.AreEqual(independent ? "cross" : null, input.Repeat(84)?.Button);
        Assert.AreEqual("cross", input.Repeat(94)?.Button);
        Assert.IsNull(input.Repeat(150));
    }

    [TestMethod]
    [DataRow(true, 34, "circle")]
    [DataRow(false, 34, null)]
    [DataRow(false, 57, "cross")]
    public void DeliveryDelayDoesNotChangeTheTimeOfAPress(bool held, int time, string? expected)
    {
        var input = new PadButtons();
        input.Read(ShortBack(null, null, false), 0);
        Assert.IsNull(input.Read(ShortBack(null, 7, true), 17));
        Assert.IsNull(input.Repeat(64));
        var delayed = ShortBack(time, 7, false);
        if (held) delayed[1] = delayed[1] with { Buttons = ["circle"] };
        Assert.AreEqual(expected, input.Read(delayed, 68)?.Button);
        Assert.IsNull(input.Repeat(150));
    }

    [TestMethod]
    public void AShortBackInTheSameReportAsAnUnmarkedCopyStillCountsOnce()
    {
        var input = new PadButtons();
        input.Read([Pro(), Xbox()], 0);
        var released = Pro() with { CircleDownMs = 7 };
        Assert.IsNull(input.Read([released, Xbox(4096) with { CrossDownMs = 12 }], 17));
        Assert.IsNull(input.Read([released, Xbox()], 34));
        Assert.IsNull(input.Repeat(80));
        Assert.IsNull(input.Read([released, Xbox(4096) with { CrossDownMs = 96 }], 100));
        Assert.AreEqual("cross", input.Repeat(150)?.Button);
    }

    [TestMethod]
    public void APlainXboxDoesNotTakeTheVetoForAnIdentifiedSteamSlot()
    {
        var input = new PadButtons();
        var pads = ShortBack(7, null, false);
        var real = Xbox() with { Id = "xbox:2" };
        input.Read([.. pads, real], 0);
        Assert.IsNull(input.Read([.. pads, real with { Buttons = ["cross"], CrossDownMs = 19 }], 19));
        Assert.IsNull(input.Read([.. ShortBack(7, 34, true), real], 34));
        Assert.IsNull(input.Read([.. ShortBack(7, 34, false), real], 51));
        Assert.AreEqual(real.Id, input.Repeat(69)?.Pad.Id);
        Assert.IsNull(input.Repeat(100));
    }

    [TestMethod]
    public void ALeftOnAnUnrelatedPadOrOutsideConfirmationStillCounts()
    {
        var input = new PadButtons();
        Controller other = Pro() with { Id = "other", Model = "other" };
        input.Read([Pro(), other, Xbox()], 0);
        Assert.AreEqual("left", input.Read([Pro(), other with { Buttons = ["left"] }, Xbox()], 10, clearing: true)?.Button);
        input.Read([Pro(), other, Xbox()], 20, clearing: true);
        Assert.AreEqual("left", input.Read([Pro(), other, Xbox(4)], 30, clearing: true)?.Button);
        input.Read([Pro(), other, Xbox()], 40, clearing: true);
        Assert.AreEqual("left", input.Read([Pro("left"), other, Xbox()], 50)?.Button);
    }

    [TestMethod]
    [DataRow(49)]
    [DataRow(50)]
    [DataRow(83)]
    public void ASlowTimerDoesNotExtendTheTimeToMatchATap(int delay)
    {
        foreach (bool timerFirst in new[] { false, true })
        foreach (bool proFirst in new[] { false, true })
        {
            var input = new PadButtons();
            var actions = new List<string>();
            void Take(PadPress? press) { if (press is PadPress key) actions.Add(key.Button); }
            input.Read([Pro(), Xbox()], 0);
            Take(input.Read(proFirst ? [Pro("circle"), Xbox()] : [Pro(), Xbox(4096)], 17));
            Take(input.Read([Pro(), Xbox()], 34));
            if (timerFirst) Take(input.Repeat(17 + delay));
            Take(input.Read(proFirst ? [Pro(), Xbox(4096)] : [Pro("circle"), Xbox()], 17 + delay));
            Take(input.Repeat(17 + delay));
            Take(input.Read([Pro(), Xbox()], 34 + delay));
            Take(input.Repeat(100 + delay));
            string[] expected = delay < 50 ? ["circle"] : proFirst ? ["circle", "cross"] : ["cross", "circle"];
            CollectionAssert.AreEqual(expected, actions, $"timer first {timerFirst}, Pro first {proFirst}");
        }
    }

    [TestMethod]
    public void APageChangeCancelsTheSecondTapEvenWhenTheFirstWasOverdue()
    {
        var input = new PadButtons();
        input.Read([Pro(), Xbox()], 0);
        Assert.IsNull(input.Read([Pro(), Xbox(4096)], 17));
        Assert.IsNull(input.Read([Pro(), Xbox()], 34));
        Assert.AreEqual("cross", input.Read([Pro("circle"), Xbox()], 100)?.Button);
        input.CancelQueued();
        Assert.IsNull(input.Repeat(100));
        Assert.IsNull(input.Read([Pro(), Xbox(4096)], 117));
        Assert.IsNull(input.Repeat(200));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnIdleProCannotMakeASonyPressGoBackTwice(bool releasedBeforeCopy)
    {
        Install();
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            await hand.Sees("Ready to play.");
            await hand.Card.Mods.Pending;
            hand.Follow("Settings");
            var page = window.Current;
            window.Search.Places = () => [home];
            var first = window.Choose(FileKind.Folder);
            void Poll(long ms, Controller sony, Controller xbox)
            {
                window.Pads.Local = () => [xbox, Pro(), sony];
                window.Pads.Tick(ms);
            }
            Poll(0, Sony(), Xbox());
            Poll(17, Sony("circle"), Xbox());
            Assert.IsTrue(first.IsCompleted);
            if (releasedBeforeCopy) Poll(34, Sony(), Xbox());
            else Poll(34, Sony("circle"), Xbox(8192));
            Poll(51, Sony(), Xbox(8192));
            Poll(68, Sony(), Xbox());
            Poll(101, Sony(), Xbox());
            Assert.AreSame(page, window.Current);
            Poll(118, Sony(), Xbox(8192));
            Poll(135, Sony(), Xbox());
            Poll(168, Sony(), Xbox());
            Assert.IsNull(window.Current);
            Assert.IsNull(await first);
        });
    }

    [TestMethod]
    [DataRow(34, 8192)]
    [DataRow(67, 8192)]
    [DataRow(34, 4096)]
    public void AHeldSonyButtonSuppressesOnlyOneMatchingCopyBeforeTheDeadline(int at, int mask)
    {
        var input = new PadButtons();
        var held = Sony("circle");
        input.Read([Pro(), Sony(), Xbox()], 0);
        Assert.AreEqual("circle", input.Read([Pro(), held, Xbox()], 17)?.Button);
        input.CancelQueued();
        if (at == 34 && mask == 8192)
        {
            Assert.IsNull(input.Read([Pro(), held, Xbox(8192)], 25));
            Assert.IsNull(input.Read([Pro(), held, Xbox()], 30));
        }
        Assert.IsNull(input.Read([Pro(), held, Xbox((ushort)mask)], at));
        Assert.IsNull(input.Read([Pro(), held, Xbox()], at + 17));
        Assert.AreEqual(mask == 8192 ? "circle" : "cross", input.Repeat(at + 50)?.Button);
        Assert.IsNull(input.Repeat(at + 100));
    }

    [TestMethod]
    public void ASecondSonyTapCountsWhileTheFirstCopyIsStillHeld()
    {
        var input = new PadButtons();
        input.Read([Sony(), Xbox()], 0);
        Assert.AreEqual("sony", input.Read([Sony("cross"), Xbox()], 17)?.Pad.Id);
        Assert.IsNull(input.Read([Sony(), Xbox(4096)], 34));
        Assert.AreEqual("sony", input.Read([Sony("cross"), Xbox(4096)], 51)?.Pad.Id);
        Assert.IsNull(input.Read([Sony(), Xbox()], 68));
        Assert.IsNull(input.Read([Sony(), Xbox(4096)], 85));
        Assert.IsNull(input.Repeat(150));
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void AReleaseCannotTurnALateCopyIntoASecondPress(string button, string translated)
    {
        var input = new PadButtons();
        var copy = Xbox() with { Buttons = [translated] };
        input.Read([Pro(), Xbox()], 0);
        Assert.AreEqual(button, input.Read([Pro(button), Xbox()], 17)?.Button);
        Assert.IsNull(input.Read([Pro(), Xbox()], 34));
        Assert.IsNull(input.Read([Pro(), copy], 51));
        Assert.IsNull(input.Read([Pro(), Xbox()], 68));
        Assert.IsNull(input.Repeat(112));
        // One echo was consumed. A later independent tap must still count.
        Assert.IsNull(input.Read([Pro(), copy], 130));
        Assert.IsNull(input.Read([Pro(), Xbox()], 147));
        Assert.AreEqual(translated, input.Repeat(180)?.Button);
    }

    [TestMethod]
    [DataRow("cross", "circle", true)]
    [DataRow("circle", "cross", true)]
    [DataRow("cross", "circle", false)]
    [DataRow("circle", "cross", false)]
    public void ANewHeldControllerCannotAnswerThroughAKnownSlot(string button, string translated, bool proJoins)
    {
        var input = new PadButtons();
        var copy = Xbox() with { Buttons = [translated] };
        input.Read([proJoins ? Xbox() : Pro()], 0);
        Assert.IsNull(input.Read([copy, Pro(button)], 17));
        Assert.IsNull(input.Read([copy, Pro(button)], 34));
        Assert.IsNull(input.Repeat(80));
        input.Read([Xbox(), Pro()], 97);
        Assert.AreEqual(button, input.Read([copy, Pro(button)], 114)?.Button);
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void AModelBindingIgnoresTheOpeningCopyAndTakesAFreshButton(string button, string translated)
    {
        var input = new PadButtons();
        var copy = Xbox() with { Buttons = [translated] };
        input.Read([Xbox(), Pro()], 0);
        Assert.AreEqual(button, input.Read([Xbox(), Pro(button)], 17)?.Button);
        Assert.IsNull(input.Read([copy, Pro(button)], 34, "xbox"));
        Assert.IsNull(input.Read([Xbox(), Pro()], 42, "xbox"));
        Assert.AreEqual(translated, input.Read([copy, Pro()], 51, "xbox")?.Button);
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void AnUnpairedXboxTapExpiresOrCancelsWithItsSource(string button, string translated)
    {
        var input = new PadButtons();
        var xbox = Xbox() with { Buttons = [translated] };
        input.Read([Pro(), Xbox()], 0);
        Assert.AreEqual(button, input.Read([Pro(button), Xbox()], 17)?.Button);
        Assert.IsNull(input.Read([Pro(), Xbox()], 34));
        Assert.IsNull(input.Read([Pro(), xbox], 67)); // the previous copy window expired
        Assert.IsNull(input.Read([Pro(), Xbox()], 84));
        Assert.IsNull(input.Repeat(116));
        Assert.AreEqual(translated, input.Repeat(117)?.Button);
        Assert.IsNull(input.Read([Pro(), xbox], 134));
        Assert.IsNull(input.Read([Pro()], 151));
        Assert.IsNull(input.Repeat(200));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DisconnectingAPadCancelsOnlyItsOwnTap(bool timerFirst)
    {
        var input = new PadButtons();
        var second = Xbox() with { Id = "xbox:2" };
        input.Read([Pro(), Xbox(), second], 0);
        Assert.IsNull(input.Read([Pro(), Xbox(4096), second], 17));
        Assert.IsNull(input.Read([Pro(), Xbox(), second], 34));
        Assert.IsNull(input.Read([Pro(), Xbox(), second with { Buttons = ["circle"] }], 50));
        if (timerFirst) Assert.AreEqual(Xbox().Id, input.Repeat(67)?.Pad.Id);
        var report = input.Read([Pro(), Xbox()], 67);
        if (timerFirst) Assert.IsNull(report);
        else Assert.AreEqual(Xbox().Id, report?.Pad.Id);
        // The disconnected source's late copy must still be swallowed.
        Assert.IsNull(input.Read([Pro("cross"), Xbox()], 84));
        Assert.IsNull(input.Repeat(120));
    }

    [TestMethod]
    public void DisconnectingAPadLeavesOtherOverdueTapsInOrder()
    {
        var input = new PadButtons();
        var second = Xbox() with { Id = "xbox:2" };
        var third = Xbox() with { Id = "xbox:3" };
        input.Read([Pro(), Xbox(), second, third], 0);
        Assert.IsNull(input.Read([Pro(), Xbox(4096), second, third], 17));
        Assert.IsNull(input.Read([Pro(), Xbox(), second with { Buttons = ["circle"] }, third], 34));
        Assert.IsNull(input.Read([Pro(), Xbox(), second, third with { Buttons = ["cross"] }], 51));
        Assert.AreEqual(Xbox().Id, input.Read([Pro(), Xbox(), second, third], 110)?.Pad.Id);
        Assert.AreEqual(third.Id, input.Read([Pro(), Xbox(), third], 111)?.Pad.Id);
        Assert.IsNull(input.Repeat(120));
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void CancelingPreservesTheFirstDeadlineAndFreshRawBindings(string button, string translated)
    {
        var input = new PadButtons();
        var copy = Xbox() with { Buttons = [translated] };
        input.Read([Pro(), Xbox()], 0);
        Assert.IsNull(input.Read([Pro(), copy], 17));
        Assert.IsNull(input.Read([Pro(), Xbox()], 34));
        input.CancelQueued();
        Assert.IsNull(input.Read([Pro(), Xbox()], 51));
        Assert.AreEqual(button, input.Read([Pro(button), Xbox()], 67)?.Button);
        Assert.IsNull(input.Repeat(100));

        // Inside the same binding the raw edge still belongs to it. Once closed it cannot become navigation.
        input.Read([Pro(), Xbox()], 120);
        Assert.IsNull(input.Read([Pro(), copy], 137, "switch2"));
        Assert.AreEqual(button, input.Read([Pro(button), copy], 154, "switch2")?.Button);
        input.Read([Pro(), Xbox()], 171);
        Assert.IsNull(input.Read([Pro(), copy], 188, "switch2"));
        input.CancelQueued();
        Assert.IsNull(input.Read([Pro(), Xbox()], 205));
        Assert.IsNull(input.Read([Pro(button), Xbox()], 222));
        Assert.IsNull(input.Repeat(300));
    }

    [TestMethod]
    [DataRow("cross", "circle", true)]
    [DataRow("circle", "cross", true)]
    [DataRow("cross", "circle", false)]
    [DataRow("circle", "cross", false)]
    [DataRow("cross", "circle", true, true)]
    [DataRow("circle", "cross", true, true)]
    [DataRow("cross", "circle", false, true)]
    [DataRow("circle", "cross", false, true)]
    public void AnInitialHoldStillSuppressesItsCopyAfterRelease(string button, string translated, bool nativeFirst, bool alone = false)
    {
        var input = new PadButtons();
        var copy = Xbox() with { Buttons = [translated] };
        input.Read([Pro(), Xbox()], 0);
        input.Reset();
        Controller[] initial = alone ? [nativeFirst ? Pro(button) : copy]
            : [nativeFirst ? Pro(button) : Pro(), nativeFirst ? Xbox() : copy];
        Assert.IsNull(input.Read(initial, 17));
        Assert.IsNull(input.Read([Pro(), Xbox()], 34));
        Assert.IsNull(input.Read([nativeFirst ? Pro() : Pro(button), nativeFirst ? copy : Xbox()], 51));
        Assert.IsNull(input.Read([Pro(), Xbox()], 68));
        Assert.IsNull(input.Repeat(120));
        Assert.AreEqual(button, input.Read([Pro(button), Xbox()], 137)?.Button);
    }

    [TestMethod]
    [DataRow("cross", "circle", true)]
    [DataRow("circle", "cross", true)]
    [DataRow("cross", "circle", false)]
    [DataRow("circle", "cross", false)]
    public void ASecondIdCanAppearAtRestAfterTheFirstTap(string button, string translated, bool nativeFirst)
    {
        foreach (bool thirdPad in new[] { false, true })
        for (int delay = 1; delay < 50; delay++)
        {
            var input = new PadButtons();
            var copy = Xbox() with { Buttons = [translated] };
            Controller[] Pads(params Controller[] pads) => thirdPad ? [.. pads, Sony()] : pads;
            input.Read(Pads(nativeFirst ? Pro() : Xbox()), 0);
            Assert.AreEqual(nativeFirst ? button : translated, input.Read(Pads(nativeFirst ? Pro(button) : copy), 10)?.Button);
            Assert.IsNull(input.Read(Pads(Pro(), Xbox()), 10 + delay / 2));
            Assert.IsNull(input.Read(Pads(nativeFirst ? Pro() : Pro(button), nativeFirst ? copy : Xbox()), 10 + delay));
            Assert.IsNull(input.Read(Pads(Pro(), Xbox()), 65));
            Assert.IsNull(input.Repeat(120));
            Assert.IsNull(input.Read(Pads(Pro(), copy), 130));
            Assert.AreEqual(translated, input.Repeat(180)?.Button);
        }
    }

    [TestMethod]
    [DataRow("cross", "circle", false)]
    [DataRow("circle", "cross", false)]
    [DataRow("cross", "circle", true)]
    [DataRow("circle", "cross", true)]
    public void EachRapidNativeTapAccountsForItsOwnCopy(string first, string second, bool longHold)
    {
        // The previous copy can still be down or its rising edge can still be in transit.
        int release = longHold ? 160 : 75;
        int next = longHold ? 180 : 80;
        for (int delay = -49; delay < 50; delay++)
        {
            var input = new PadButtons();
            var actions = new List<string>();
            input.Read([Pro(), Xbox()], 0);
            for (int at = 10; at <= 300; at++)
            {
                string[] Buttons(int ms, string a, string b) =>
                    ms >= 60 && ms < release ? [a] : ms >= next && ms < next + 15 ? [b] : [];
                var copy = Xbox() with { Buttons = Buttons(at - delay, second, first) };
                if (input.Read([Pro(Buttons(at, first, second)), copy], at) is PadPress action) actions.Add(action.Button);
                if (input.Repeat(at) is PadPress timer) actions.Add(timer.Button);
            }
            CollectionAssert.AreEqual(new[] { first, second }, actions, $"delay {delay}");
        }
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void TheSelectedLayoutGetsOneFreshTapInEitherOrder(string button, string translated)
    {
        foreach (var model in new string?[] { null, "switch2", "xbox" })
        for (int delay = -49; delay <= 49; delay++)
        {
            var input = new PadButtons();
            input.Read([Pro(), Xbox()], 0);
            var actions = new List<string>();
            for (int at = 10; at <= 180; at++)
            {
                var pro = at is >= 60 and < 70 ? Pro(button) : Pro();
                var copy = at - delay is >= 60 and < 70 ? Xbox() with { Buttons = [translated] } : Xbox();
                var press = input.Read([pro, copy], at, actions.Count == 0 ? model : null);
                if (press is PadPress key) { actions.Add(key.Button); input.CancelQueued(); }
                if (input.Repeat(at) is PadPress timer) actions.Add(timer.Button);
            }
            CollectionAssert.AreEqual(new[] { model == "xbox" ? translated : button }, actions, $"{model} delay {delay}");
        }
    }

    [TestMethod]
    [DataRow("pad", "cross", true)]
    [DataRow("pad", "circle", true)]
    [DataRow("keyboard", "cross", true)]
    [DataRow("keyboard", "circle", true)]
    [DataRow("pad", "cross")]
    [DataRow("pad", "circle")]
    [DataRow("keyboard", "cross")]
    [DataRow("keyboard", "circle")]
    [DataRow("focus", "cross")]
    [DataRow("unchanged", "cross")]
    public void DelayedFileChoiceBelongsToTheOriginalSelection(string change, string button, bool translated = false)
    {
        File.WriteAllBytes(Path.Combine(home, "Second.iso"), TinyDisc.American);
        InWindow(async hand =>
        {
            var window = (MainWindow)hand.Window;
            window.Search.Places = () => [home];
            await hand.Sees("Choose disc image…");
            var answer = window.Choose(FileKind.Disc);
            var files = hand.All<ListBox>().Single();
            await Until(() => files.Items.Count >= 3);
            files.Focus();
            var first = ((FileEntry)files.SelectedItem!).Path;
            void Poll(long ms, string[] pressed, params string[] native)
            {
                window.Pads.Local = () => [Pro(native), Xbox() with { Buttons = pressed }];
                window.Pads.Tick(ms);
            }
            Poll(0, []);
            Poll(17, [button]);
            if (change == "keyboard") hand.Type(Keys.Down);
            if (change == "focus") hand.Button("Back").Focus();
            string[] held = translated ? [button] : [];
            if (change == "pad") held = [.. held, "down"];
            Poll(34, held);
            if (translated) Poll(51, held, button == "circle" ? "cross" : "circle");
            else Poll(51, []);
            Assert.IsFalse(answer.IsCompleted);
            Poll(80, []);
            if (change == "unchanged")
            {
                Assert.IsTrue(answer.IsCompleted);
                Assert.AreEqual(first, await answer);
                return;
            }
            Assert.IsFalse(answer.IsCompleted);
            if (change != "focus") Assert.AreEqual(1, files.SelectedIndex);
            if (translated)
            {
                string second = ((FileEntry)files.SelectedItem!).Path;
                Poll(97, [], "cross");
                Assert.IsTrue(answer.IsCompleted);
                Assert.AreEqual(second, await answer);
            }
            else
            {
                hand.Press("Back");
                Assert.IsNull(await answer);
            }
        });
    }
}

public sealed partial class ComfortTests
{
    static object[] ProAndXbox(string[] pro, string[] xbox) =>
        [Pad("xbox:1", "Xbox controller", "xbox", "other", buttons: xbox), Pad("switch2:1", "Pro", "switch2", buttons: pro)];

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void OneMirroredLeftCannotClearL2(bool proFirst)
    {
        Install();
        Report(ProAndXbox([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            var stream = hand.Card.Port.Pads;
            await stream.Pause();
            try
            {
                var input = ((MainWindow)hand.Window).Pads;
                var xbox = PadDevices.XboxPad(0, default);
                var pro = xbox with { Id = "joy:0", Model = "switch2", Connection = "" };
                void Poll(long ms, bool? fromPro = null)
                {
                    input.Local = () => [xbox with { Buttons = fromPro == false ? ["left"] : [] },
                        pro with { Buttons = fromPro == true ? ["left"] : [] }];
                    input.Tick(ms);
                }
                Poll(0);
                var l2 = Binding(hand, "L2");
                l2.Focus();
                Assert.IsTrue(l2.CanClear);
                Assert.AreEqual("l2", l2.Keys);
                Poll(17, proFirst);
                Poll(34);
                Poll(51, !proFirst);
                Poll(54);
                Assert.AreEqual("l2", l2.Keys);
                Assert.IsFalse(File.Exists(FilePath));
                Poll(60, !proFirst); // a fresh press on the same source
                Assert.AreEqual("", l2.Keys);
                Assert.AreEqual("", Own().Get("controller", "l2"));
            }
            finally { stream.Resume(); }
        });
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void ANewSwitchBindingCannotTakeAPressThatPredatesIt(string button, string translated)
    {
        Install();
        Report(ProAndXbox([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            // Freeze the fake feed and drive the local reader on the UI thread at exact intervals.
            var stream = hand.Card.Port.Pads;
            await stream.Pause();
            try
            {
                var input = ((MainWindow)hand.Window).Pads;
                var xbox = PadDevices.XboxPad(0, default);
                var pro = xbox with { Id = "pro", Model = "switch2", Connection = "usb" };
                void Poll(long ms, string[] native, string[] copy)
                {
                    input.Local = () => [pro with { Buttons = native }, xbox with { Buttons = copy }];
                    input.Tick(ms);
                }
                Poll(0, [], []);
                hand.Choose("Layout for", "Switch 2 Pro Controller");
                var triangle = Binding(hand, "Triangle");
                triangle.Focus();
                Poll(17, [], [translated]);
                Press(triangle);
                Poll(34, [], []);
                Poll(51, [button], []);
                Assert.IsTrue(triangle.Waiting);
                Assert.AreEqual("triangle", triangle.Keys);
                Poll(56, [], []);
                Poll(60, [button], []);
                Assert.IsFalse(triangle.Waiting);
                Assert.AreEqual(button, triangle.Keys);
            }
            finally { stream.Resume(); }
        });
    }

    [TestMethod]
    [DataRow("cross", "circle")]
    [DataRow("circle", "cross")]
    public void AllControllersUsesTheNativeTapAndDoesNotReopenTheBinding(string button, string translated)
    {
        Install();
        Report(ProAndXbox([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            Assert.AreEqual("All controllers", hand.Chosen("Layout for"));
            var triangle = Binding(hand, "Triangle");
            Press(triangle);
            await Reports(hand, ProAndXbox([], [translated]), ProAndXbox([], []),
                ProAndXbox([button], []), ProAndXbox([], []));
            Assert.AreEqual(button, triangle.Keys);
            Assert.IsFalse(triangle.Waiting);
            Assert.IsInstanceOfType<ControlsPage>(((MainWindow)hand.Window).Current);
        });
    }

    [TestMethod]
    public void AnXboxLayoutDoesNotAssignTheTranslatedOpener()
    {
        Install();
        Report(ProAndXbox([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            hand.Choose("Layout for", "Xbox controller");
            var triangle = Binding(hand, "Triangle");
            triangle.Focus();
            await Reports(hand, ProAndXbox(["cross"], []), ProAndXbox(["cross"], ["circle"]), ProAndXbox([], []));
            Assert.IsTrue(triangle.Waiting);
            Assert.AreEqual("triangle", triangle.Keys);
            Assert.AreEqual("circle", Binding(hand, "Circle").Keys);
            await Reports(hand, ProAndXbox([], ["circle"]), ProAndXbox([], []));
            Assert.IsFalse(triangle.Waiting);
            Assert.AreEqual("circle", triangle.Keys);
        });
    }

    [TestMethod]
    public void ALateCopyCannotCloseTheOpenLayout()
    {
        Install();
        Report(ProAndXbox([], []));
        InSettings(async hand =>
        {
            await Open(hand, "Controls");
            await Until(() => Box(hand, "Layout for").Items.Count == 3);
            var layout = Box(hand, "Button layout");
            layout.Focus();
            await Reports(hand, ProAndXbox(["cross"], []), ProAndXbox([], []), ProAndXbox([], ["circle"]), ProAndXbox([], []));
            Assert.IsTrue(layout.DroppedDown);
            await Reports(hand, ProAndXbox([], ["cross"]), ProAndXbox(["down"], ["down"]), ProAndXbox([], []));
            await Task.Delay(120);
            Assert.IsTrue(layout.DroppedDown);
            Assert.AreEqual("Like modern games", layout.Text);
            Assert.IsFalse(File.Exists(FilePath));
        });
    }
}
