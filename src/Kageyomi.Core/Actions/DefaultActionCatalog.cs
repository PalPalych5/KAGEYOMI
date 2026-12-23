using System;
using System.Collections.Generic;
using System.Linq;

namespace Kageyomi.Core
{
   /// <summary>
   /// Начальный каталог приёмов и действий.
   /// </summary>
   public sealed class DefaultActionCatalog : IActionCatalog
   {
      private static readonly IReadOnlyList<MoveDirection> ForwardBackward =
          new[] { MoveDirection.Forward, MoveDirection.Backward };

      private static readonly IReadOnlyList<MoveDirection> JumpDirections =
          new[] { MoveDirection.Neutral, MoveDirection.Forward, MoveDirection.Backward };

      private static readonly IReadOnlyList<MoveIntensity> ThreeIntensities =
          new[] { MoveIntensity.Low, MoveIntensity.Medium, MoveIntensity.High };

      private static readonly IReadOnlyList<MoveIntensity> LowHigh =
          new[] { MoveIntensity.Low, MoveIntensity.High };

      private static readonly IReadOnlyList<TimedBox> DefaultStandingHurtboxTimeline =
          new[] { new TimedBox(0, 120, SimulationConstants.DefaultStandingHurtbox) };

      /// <summary>
      /// Контекстное действие Burst: доступно по GetById("burst") для SnapshotMapper и CombatResolver,
      /// но не включается в GetAll(), чтобы не отображаться как обычная атакующая кнопка.
      /// </summary>
      public static ActionDefinition BurstAction { get; } = new()
      {
         Id = "burst",
         DisplayName = "Burst",
         Description = "Защитно-отталкивающий импульс за полную шкалу Burst; прерывает серию, но допускает блок, парирование и уклонение.",
         Category = ActionCategory.Defense,
         AllowedStates = AllowedFighterState.Hitstun | AllowedFighterState.Knockdown,
         StartupFrames = SimulationConstants.BurstStartupFrames,
         ActiveFrames = SimulationConstants.BurstActiveFrames,
         RecoveryFrames = SimulationConstants.BurstRecoveryFrames,
         Damage = 0,
         HitstunFrames = SimulationConstants.BurstHitstunFrames,
         BlockstunFrames = SimulationConstants.BurstBlockstunFrames,
         Knockback = new IntVector2(SimulationConstants.BurstKnockbackX, SimulationConstants.BurstKnockbackY),
         AttackHeight = AttackHeight.Mid,
         ResourceCost = new ActionResourceCost(BurstCost: SimulationConstants.MaxBurstMeter),
         HitboxTimeline = new[]
         {
            new TimedBox(
                SimulationConstants.BurstStartupFrames,
                SimulationConstants.BurstStartupFrames + SimulationConstants.BurstActiveFrames - 1,
                new IntRect(-900, 0, 1800, 1800),
                HitboxKind.Burst)
         },
         HurtboxTimeline = DefaultStandingHurtboxTimeline,
         AnimationState = FighterAnimationState.Burst
      };

      private readonly Dictionary<string, ActionDefinition> _actions;
      private readonly IReadOnlyList<ActionDefinition> _ordered;

      public DefaultActionCatalog()
      {
         var list = new List<ActionDefinition>
         {
            new()
            {
               Id = "step",
               DisplayName = "Шаг",
               Description = "Короткое перемещение вперёд или назад с выбором дистанции.",
               Category = ActionCategory.Movement,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 0,
               ActiveFrames = 8,
               RecoveryFrames = 2,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               CancelRules = new ActionCancelRules { AllowFreeCancel = true, FreeCancelMinFrame = 3 },
               ParamSchema = new ActionParamSchema { AllowedDirections = ForwardBackward, AllowedIntensities = ThreeIntensities, SupportsFreeCancelArming = true },
               AnimationState = FighterAnimationState.WalkForward
            },
            new()
            {
               Id = "dash",
               DisplayName = "Рывок",
               Description = "Быстрое сближение или отступление с последующим восстановлением.",
               Category = ActionCategory.Movement,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 2,
               ActiveFrames = 8,
               RecoveryFrames = 6,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               CancelRules = new ActionCancelRules { AllowFreeCancel = true, FreeCancelMinFrame = 4 },
               ParamSchema = new ActionParamSchema { AllowedDirections = ForwardBackward, AllowedIntensities = LowHigh, SupportsFreeCancelArming = true },
               AnimationState = FighterAnimationState.Dash
            },
            new()
            {
               Id = "jump",
               DisplayName = "Прыжок",
               Description = "Прыжок с выбором направления и высоты траектории.",
               Category = ActionCategory.Movement,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 3,
               ActiveFrames = 10,
               RecoveryFrames = 0,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               ParamSchema = new ActionParamSchema { AllowedDirections = JumpDirections, AllowedIntensities = LowHigh },
               AnimationState = FighterAnimationState.Jump
            },
            new()
            {
               Id = "air_dash",
               DisplayName = "Воздушный рывок",
               Description = "Корректировка траектории в воздухе (расходует Air Option).",
               Category = ActionCategory.Movement,
               AllowedStates = AllowedFighterState.Air,
               StartupFrames = 1,
               ActiveFrames = 8,
               RecoveryFrames = 4,
               ResourceCost = new ActionResourceCost(AirOptionCost: 1),
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               ParamSchema = new ActionParamSchema { AllowedDirections = ForwardBackward },
               AnimationState = FighterAnimationState.AirDash
            },
            new()
            {
               Id = "wait",
               DisplayName = "Ожидание",
               Description = "Короткая пауза без защиты; на земле остаётся на месте, в воздухе сохраняет текущую инерцию и гравитацию.",
               Category = ActionCategory.System,
               AllowedStates = AllowedFighterState.Ground | AllowedFighterState.Air,
               StartupFrames = 0,
               ActiveFrames = 6,
               RecoveryFrames = 0,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.Idle
            },
            new()
            {
               Id = "quick_strike",
               DisplayName = "Быстрый удар",
               Description = "Быстрая ближняя атака для перехвата и начала комбо.",
               Category = ActionCategory.Attack,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 4,
               ActiveFrames = 2,
               RecoveryFrames = 8,
               Damage = 6,
               HitstunFrames = 12,
               BlockstunFrames = 6,
               Knockback = new IntVector2(160, 0),
               AttackHeight = AttackHeight.Mid,
               HitboxTimeline = new[] { new TimedBox(4, 5, new IntRect(200, 900, 750, 400)) },
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               CancelRules = new ActionCancelRules { AllowFreeCancel = true, FreeCancelMinFrame = 6, AllowHitCancel = true },
               ParamSchema = new ActionParamSchema { SupportsFreeCancelArming = true },
               AnimationState = FighterAnimationState.AttackActive
            },
            new()
            {
               Id = "heavy_strike",
               DisplayName = "Сильный удар",
               Description = "Медленная мощная атака с высоким уроном и отбрасыванием.",
               Category = ActionCategory.Attack,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 9,
               ActiveFrames = 3,
               RecoveryFrames = 13,
               Damage = 15,
               HitstunFrames = 20,
               BlockstunFrames = 10,
               Knockback = new IntVector2(260, 125),
               AttackHeight = AttackHeight.High,
               HitboxTimeline = new[] { new TimedBox(9, 11, new IntRect(200, 800, 1050, 550)) },
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               CancelRules = new ActionCancelRules { AllowFreeCancel = true, FreeCancelMinFrame = 12 },
               ParamSchema = new ActionParamSchema { SupportsFreeCancelArming = true },
               AnimationState = FighterAnimationState.AttackActive
            },
            new()
            {
               Id = "sweep",
               DisplayName = "Подсечка",
               Description = "Нижняя атака с высоким риском и наградой: долгое падение при попадании, серьёзное наказание при блоке.",
               Category = ActionCategory.Attack,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 7,
               ActiveFrames = 3,
               RecoveryFrames = 16,
               Damage = 8,
               HitstunFrames = 24,
               BlockstunFrames = 6,
               Knockback = new IntVector2(140, 40),
               CausesKnockdown = true,
               AttackHeight = AttackHeight.Low,
               HitboxTimeline = new[] { new TimedBox(7, 9, new IntRect(150, 0, 950, 450)) },
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               CancelRules = new ActionCancelRules { AllowFreeCancel = true, FreeCancelMinFrame = 10 },
               ParamSchema = new ActionParamSchema { SupportsFreeCancelArming = true },
               AnimationState = FighterAnimationState.AttackActive
            },
            new()
            {
               Id = "uppercut",
               DisplayName = "Апперкот",
               Description = "Восходящий удар против прыжков, подбрасывает цель.",
               Category = ActionCategory.Attack,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 6,
               ActiveFrames = 3,
               RecoveryFrames = 16,
               Damage = 10,
               HitstunFrames = 22,
               BlockstunFrames = 10,
               Knockback = new IntVector2(110, 425),
               AttackHeight = AttackHeight.Mid,
               HitboxTimeline = new[] { new TimedBox(6, 8, new IntRect(150, 700, 650, 1900)) },
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.AttackActive
            },
            new()
            {
               Id = "air_strike",
               DisplayName = "Воздушный удар",
               Description = "Атака, выполняемая в воздухе.",
               Category = ActionCategory.Attack,
               AllowedStates = AllowedFighterState.Air,
               StartupFrames = 5,
               ActiveFrames = 3,
               RecoveryFrames = 10,
               Damage = 8,
               HitstunFrames = 14,
               BlockstunFrames = 7,
               Knockback = new IntVector2(180, 150),
               AttackHeight = AttackHeight.High,
               HitboxTimeline = new[] { new TimedBox(5, 7, new IntRect(150, 400, 800, 600)) },
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               CancelRules = new ActionCancelRules { AllowHitCancel = true },
               AnimationState = FighterAnimationState.AttackActive
            },
            new()
            {
               Id = "grab",
               DisplayName = "Захват",
               Description = "Ближняя атака, обходящая обычный блок.",
               Category = ActionCategory.Attack,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 5,
               ActiveFrames = 1,
               RecoveryFrames = 14,
               Damage = 10,
               HitstunFrames = 18,
               Knockback = new IntVector2(180, 60),
               CausesKnockdown = true,
               AttackHeight = AttackHeight.Throw,
               HitboxTimeline = new[] { new TimedBox(5, 5, new IntRect(150, 700, 550, 700), HitboxKind.Throw) },
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.AttackActive
            },
            new()
            {
               Id = "energy_wave",
               DisplayName = "Энергетическая волна",
               Description = "Суперприём: запускает прямолинейный снаряд за полную шкалу Super.",
               Category = ActionCategory.Super,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 12,
               ActiveFrames = 1,
               RecoveryFrames = 14,
               Damage = 14,
               HitstunFrames = 18,
               BlockstunFrames = 10,
               Knockback = new IntVector2(280, 150),
               AttackHeight = AttackHeight.Mid,
               ResourceCost = new ActionResourceCost(SuperCost: SimulationConstants.MaxSuperMeter),
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.AttackActive,
               SpawnsProjectile = true
            },
            new()
            {
               Id = "high_block",
               DisplayName = "Верхний блок",
               Description = "Защищает от верхних и средних атак; открывает окно Parry в первые 2 кадра.",
               Category = ActionCategory.Defense,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 0,
               ActiveFrames = 12,
               RecoveryFrames = 2,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.HighBlock
            },
            new()
            {
               Id = "low_block",
               DisplayName = "Нижний блок",
               Description = "Защищает от нижних и средних атак; открывает окно Parry в первые 2 кадра и даёт преимущество против подсечки.",
               Category = ActionCategory.Defense,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 0,
               ActiveFrames = 12,
               RecoveryFrames = 2,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.LowBlock
            },
            new()
            {
               Id = "air_block",
               DisplayName = "Воздушный блок",
               Description = "Блокирование подходящих атак в воздухе; открывает окно Parry в первые 2 кадра.",
               Category = ActionCategory.Defense,
               AllowedStates = AllowedFighterState.Air,
               StartupFrames = 0,
               ActiveFrames = 12,
               RecoveryFrames = 2,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               AnimationState = FighterAnimationState.AirBlock
            },
            new()
            {
               Id = "dodge",
               DisplayName = "Уклонение",
               Description = "Короткий сдвиг с временной неуязвимостью к ударам и последующим восстановлением.",
               Category = ActionCategory.Defense,
               AllowedStates = AllowedFighterState.Ground,
               StartupFrames = 1,
               ActiveFrames = 6,
               RecoveryFrames = 9,
               HurtboxTimeline = DefaultStandingHurtboxTimeline,
               ParamSchema = new ActionParamSchema { AllowedDirections = ForwardBackward },
               AnimationState = FighterAnimationState.Dodge
            },
            new()
            {
               Id = "getup",
               DisplayName = "Подъём",
               Description = "Обычное восстановление на месте после падения.",
               Category = ActionCategory.Defense,
               AllowedStates = AllowedFighterState.Knockdown,
               StartupFrames = 0,
               ActiveFrames = 8,
               RecoveryFrames = 2,
               AnimationState = FighterAnimationState.Getup
            },
            new()
            {
               Id = "tech_roll",
               DisplayName = "Перекат",
               Description = "Подъём со смещением и коротким защитным окном.",
               Category = ActionCategory.Defense,
               AllowedStates = AllowedFighterState.Knockdown,
               StartupFrames = 0,
               ActiveFrames = 10,
               RecoveryFrames = 4,
               ParamSchema = new ActionParamSchema { AllowedDirections = ForwardBackward },
               AnimationState = FighterAnimationState.TechRoll
            }
         };

         _ordered = ImmutableHelpers.Freeze(list);
         _actions = list.ToDictionary(a => a.Id, StringComparer.Ordinal);
      }

      public ActionDefinition? GetById(string actionId)
      {
         if (string.Equals(actionId, BurstAction.Id, StringComparison.Ordinal))
            return BurstAction;

         return _actions.TryGetValue(actionId, out var def) ? def : null;
      }

      public IReadOnlyList<ActionDefinition> GetAll() => _ordered;
   }
}