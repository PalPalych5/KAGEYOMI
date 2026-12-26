using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kageyomi.App.Audio;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class CombatAudioTests
{
    [Fact]
    public void MapsCombatEventTypesToSemanticCues()
    {
        var events = new[]
        {
            AudioTestData.Event(CombatEventType.Hit, actionId: "quick_strike", damage: 6),
            AudioTestData.Event(CombatEventType.Block, actionId: "quick_strike"),
            AudioTestData.Event(CombatEventType.Parry, actionId: "quick_strike"),
            AudioTestData.Event(CombatEventType.Clash, actionId: "quick_strike"),
            AudioTestData.Event(CombatEventType.Burst, actionId: "burst"),
            AudioTestData.Event(CombatEventType.ProjectileSpawned, actionId: "energy_wave"),
            AudioTestData.Event(CombatEventType.FreeCancel, actionId: "quick_strike"),
            AudioTestData.Event(CombatEventType.HitCancel, actionId: "quick_strike"),
            AudioTestData.Event(CombatEventType.ProjectileExpired, actionId: "energy_wave")
        };

        var cues = CombatAudioMapper.Map(events);
        Assert.Equal(new[]
        {
            AudioCombatCue.HitLight,
            AudioCombatCue.Block,
            AudioCombatCue.Parry,
            AudioCombatCue.Clash,
            AudioCombatCue.Burst,
            AudioCombatCue.AttackSuper,
            AudioCombatCue.Cancel,
            AudioCombatCue.Cancel
        }, cues);
    }

    [Fact]
    public void SelectsLightOrHeavyHitByDamageAndAction()
    {
        Assert.Equal(AudioCombatCue.HitHeavy,
            CombatAudioMapper.Map([AudioTestData.Event(CombatEventType.Hit, actionId: "heavy_strike", damage: 14)])[0]);
        Assert.Equal(AudioCombatCue.HitHeavy,
            CombatAudioMapper.Map([AudioTestData.Event(CombatEventType.Hit, actionId: "sweep", damage: 8)])[0]);
        Assert.Equal(AudioCombatCue.HitLight,
            CombatAudioMapper.Map([AudioTestData.Event(CombatEventType.Hit, actionId: "quick_strike", damage: 6)])[0]);
        Assert.Equal(AudioCombatCue.HitLight,
            CombatAudioMapper.Map([AudioTestData.Event(CombatEventType.Trade, actionId: "quick_strike", damage: 6)])[0]);
    }

    [Fact]
    public void SkipsDuplicateKnockdownAndBurstFollowUpHit()
    {
        var hit = AudioTestData.Event(CombatEventType.Hit, actionId: "sweep", damage: 8, frame: 5);
        var knockdown = AudioTestData.Event(CombatEventType.Knockdown, actionId: "sweep", frame: 5);
        Assert.Equal(new[] { AudioCombatCue.HitHeavy }, CombatAudioMapper.Map([hit, knockdown]));

        var otherKnockdown = AudioTestData.Event(CombatEventType.Knockdown, actionId: "grab", frame: 5);
        Assert.Equal(new[] { AudioCombatCue.HitHeavy, AudioCombatCue.Knockdown },
            CombatAudioMapper.Map([hit, otherKnockdown]));

        var burst = AudioTestData.Event(CombatEventType.Burst, actionId: "burst", frame: 7);
        var burstHit = AudioTestData.Event(CombatEventType.Hit, actionId: "burst", damage: 0, frame: 9);
        Assert.Equal(new[] { AudioCombatCue.Burst }, CombatAudioMapper.Map([burst, burstHit]));
    }

    [Fact]
    public void FinishEventsAreHandledByOutcomeStinger()
    {
        var events = new[]
        {
            AudioTestData.Event(CombatEventType.Knockout),
            AudioTestData.Event(CombatEventType.Timeout),
            AudioTestData.Event(CombatEventType.Draw, actionId: null)
        };
        Assert.Empty(CombatAudioMapper.Map(events));
    }

    [Fact]
    public void ActionDetectorEmitsOncePerActionStartAndNotOnRepaint()
    {
        var detector = new BattleActionAudioDetector();
        var frame10 = AudioTestData.Frame(10, player1Action: "quick_strike", player1MoveFrame: 1);
        Assert.Equal(new[] { AudioCombatCue.AttackLight }, detector.Observe(frame10));
        Assert.Empty(detector.Observe(frame10));

        var frame11 = AudioTestData.Frame(11, player1Action: "quick_strike", player1MoveFrame: 2);
        Assert.Empty(detector.Observe(frame11));

        var frame12 = AudioTestData.Frame(12,
            player1Action: "heavy_strike", player1MoveFrame: 1,
            player2Action: "air_strike", player2MoveFrame: 1);
        Assert.Equal(new[] { AudioCombatCue.AttackHeavy, AudioCombatCue.AttackLight }, detector.Observe(frame12));

        var energyWave = AudioTestData.Frame(20, player1Action: "energy_wave", player1MoveFrame: 1);
        Assert.Empty(detector.Observe(energyWave));
        Assert.Empty(detector.Observe(AudioTestData.Frame(21, player1Action: "wait", player1MoveFrame: 1)));

        detector.Reset();
        Assert.Equal(new[] { AudioCombatCue.AttackLight },
            detector.Observe(AudioTestData.Frame(10, player1Action: "quick_strike", player1MoveFrame: 1)));

        detector.Synchronize(AudioTestData.Frame(30, player1Action: "heavy_strike", player1MoveFrame: 1));
        Assert.Empty(detector.Observe(AudioTestData.Frame(30, player1Action: "heavy_strike", player1MoveFrame: 1)));
        Assert.Empty(detector.Observe(AudioTestData.Frame(31, player1Action: "heavy_strike", player1MoveFrame: 2)));
        Assert.Equal(new[] { AudioCombatCue.AttackLight },
            detector.Observe(AudioTestData.Frame(32, player1Action: "quick_strike", player1MoveFrame: 1)));
    }

    [Fact]
    public void BattleAudioFeedRejectsCallsFromForeignThread()
    {
        var feed = new BattleAudioFeed(new RecordingGameAudio());
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                feed.Reset();
            }
            catch (Exception error)
            {
                caught = error;
            }
        });
        thread.Start();
        thread.Join();
        Assert.IsType<InvalidOperationException>(caught);
    }

    [Fact]
    public void BattleAudioFeedGatesPausedCuesAndReplaysHistoryDeterministically()
    {
        var audio = new RecordingGameAudio();
        var feed = new BattleAudioFeed(audio);
        var frame1 = AudioTestData.Frame(1, player1Action: "quick_strike", player1MoveFrame: 1);
        var hit = AudioTestData.Event(CombatEventType.Hit, actionId: "quick_strike", damage: 6, frame: 1);

        feed.OnFrameDisplayed(frame1);
        feed.OnFrameDisplayed(frame1);
        feed.OnCombatEvents([hit]);
        Assert.Equal(new[] { AudioCombatCue.AttackLight, AudioCombatCue.HitLight }, audio.CombatCues);

        feed.SetPaused(true);
        Assert.True(feed.IsPaused);
        feed.OnFrameDisplayed(AudioTestData.Frame(2, player2Action: "heavy_strike", player2MoveFrame: 1));
        feed.OnCombatEvents([AudioTestData.Event(CombatEventType.Block)]);
        Assert.Equal(2, audio.CombatCues.Count);

        feed.SetPaused(false);
        feed.OnFrameDisplayed(AudioTestData.Frame(2, player2Action: "heavy_strike", player2MoveFrame: 1));
        Assert.Equal(AudioCombatCue.AttackHeavy, audio.CombatCues[^1]);

        feed.SynchronizeFrame(AudioTestData.Frame(10, player1Action: "uppercut", player1MoveFrame: 1));
        feed.OnFrameDisplayed(AudioTestData.Frame(10, player1Action: "uppercut", player1MoveFrame: 1));
        Assert.Equal(3, audio.CombatCues.Count);

        feed.Reset();
        feed.OnFrameDisplayed(AudioTestData.Frame(10, player1Action: "uppercut", player1MoveFrame: 1));
        Assert.Equal(4, audio.CombatCues.Count);
        Assert.Equal(AudioCombatCue.AttackHeavy, audio.CombatCues[^1]);
    }
}
