using System;

namespace Kageyomi.Core.Simulation
{
   /// <summary>
   /// Пространственная физика арены: перемещение, гравитация, приземление, симметричный pushbox и обновление Facing.
   /// </summary>
   internal static class ArenaPhysics
   {
      public static (int MinX, int MaxX) GetHorizontalBounds(ArenaState arena)
      {
         int minX = arena.LeftBound + SimulationConstants.FighterPushboxHalfWidth;
         int maxX = arena.RightBound - SimulationConstants.FighterPushboxHalfWidth;

         if (minX <= maxX)
            return (minX, maxX);

         int center = (arena.LeftBound + arena.RightBound) / 2;
         return (center, center);
      }

      public static void StepMovementAndCollisions(GameState state)
      {
         var (minX, maxX) = GetHorizontalBounds(state.Arena);
         var p1Before = state.Player1.Position;
         var p2Before = state.Player2.Position;
         int previousDx = p2Before.X - p1Before.X;

         ApplyVelocityAndClamp(state.Player1, state.Arena, minX, maxX, ShouldApplyGravity(state.Player1));
         ApplyVelocityAndClamp(state.Player2, state.Arena, minX, maxX, ShouldApplyGravity(state.Player2));

         ResolvePushbox(state.Player1, state.Player2, previousDx, minX, maxX);

         state.Player1.FrameDisplacement = state.Player1.Position - p1Before;
         state.Player2.FrameDisplacement = state.Player2.Position - p2Before;
      }

      public static void UpdateFacingDirections(GameState state)
      {
         UpdateSingleFacing(state.Player1, state.Player2);
         UpdateSingleFacing(state.Player2, state.Player1);
      }

      private static bool ShouldApplyGravity(FighterState fighter) =>
          !(fighter.CurrentMoveId == "air_dash" &&
            fighter.MovePhase is MovePhase.Startup or MovePhase.Active);

      /// <summary>
      /// Выполняет один вертикальный шаг с гравитацией и проверкой приземления.
      /// Возвращает true, если боец коснулся пола арены.
      /// </summary>
      public static bool StepVertical(ref int y, ref int vy, int floorY, bool applyGravity = true)
      {
         int nextY = y + vy;
         if (nextY <= floorY)
         {
            y = floorY;
            vy = 0;
            return true;
         }

         y = nextY;
         vy = applyGravity
             ? Math.Max(SimulationConstants.MaxFallSpeedPerFrame, vy - SimulationConstants.GravityPerFrame)
             : 0;
         return false;
      }

      private static void ApplyVelocityAndClamp(
                FighterState fighter,
                ArenaState arena,
                int minX,
                int maxX,
                bool applyGravity)
      {
         int clampedX = Math.Clamp(fighter.Position.X + fighter.Velocity.X, minX, maxX);
         if (fighter.Grounded)
         {
            int nextY = fighter.Position.Y + fighter.Velocity.Y;
            fighter.Position = new IntVector2(clampedX, Math.Max(arena.FloorY, nextY));
            return;
         }

         int y = fighter.Position.Y;
         int vy = fighter.Velocity.Y;
         bool landed = StepVertical(ref y, ref vy, arena.FloorY, applyGravity);
         if (landed)
         {
            fighter.Position = new IntVector2(clampedX, y);
            fighter.Grounded = true;
            fighter.Velocity = IntVector2.Zero;
            fighter.AirOptionsRemaining = SimulationConstants.DefaultMaxAirOptions;
            return;
         }

         fighter.Position = new IntVector2(clampedX, y);
         if (!applyGravity)
            vy = fighter.Velocity.Y;
         fighter.Velocity = new IntVector2(fighter.Velocity.X, vy);
      }

      private static void ResolvePushbox(
          FighterState p1,
          FighterState p2,
          int previousDx,
          int minX,
          int maxX)
      {
         // Если один из бойцов достаточно высоко в воздухе, pushbox не блокирует проход под ним
         if (Math.Abs(p1.Position.Y - p2.Position.Y) >= SimulationConstants.FighterPushboxHeight)
            return;

         int minDistance = SimulationConstants.FighterPushboxHalfWidth * 2;
         int dx = p2.Position.X - p1.Position.X;
         bool crossedThrough = previousDx != 0 && (dx == 0 || Math.Sign(dx) != Math.Sign(previousDx));

         if (!crossedThrough && Math.Abs(dx) >= minDistance)
            return;

         var (left, right) = SelectLeftAndRightFighters(p1, p2, dx, previousDx);

         if (crossedThrough)
         {
            int midpoint = (left.Position.X + right.Position.X) / 2;
            left.Position = new IntVector2(
                Math.Clamp(midpoint - SimulationConstants.FighterPushboxHalfWidth, minX, maxX),
                left.Position.Y);
            right.Position = new IntVector2(
                Math.Clamp(midpoint + SimulationConstants.FighterPushboxHalfWidth, minX, maxX),
                right.Position.Y);
         }
         else
         {
            int overlap = minDistance - Math.Abs(dx);
            int pushEach = (overlap + 1) / 2;

            left.Position = new IntVector2(Math.Clamp(left.Position.X - pushEach, minX, maxX), left.Position.Y);
            right.Position = new IntVector2(Math.Clamp(right.Position.X + pushEach, minX, maxX), right.Position.Y);
         }

         int remaining = minDistance - (right.Position.X - left.Position.X);
         if (remaining > 0)
         {
            if (left.Position.X <= minX)
            {
               right.Position = new IntVector2(
                   Math.Clamp(left.Position.X + minDistance, minX, maxX),
                   right.Position.Y);
            }
            else if (right.Position.X >= maxX)
            {
               left.Position = new IntVector2(
                   Math.Clamp(right.Position.X - minDistance, minX, maxX),
                   left.Position.Y);
            }
         }
      }

      private static (FighterState Left, FighterState Right) SelectLeftAndRightFighters(
          FighterState p1,
          FighterState p2,
          int dx,
          int previousDx)
      {
         if (previousDx > 0) return (p1, p2);
         if (previousDx < 0) return (p2, p1);
         if (dx > 0) return (p1, p2);
         if (dx < 0) return (p2, p1);

         if (p1.Facing != p2.Facing)
            return p1.Facing == FacingDirection.Right ? (p1, p2) : (p2, p1);

         return (p1, p2);
      }

      private static void UpdateSingleFacing(FighterState fighter, FighterState opponent)
      {
         if (!fighter.IsReadyForNewMove)
            return;

         if (opponent.Position.X > fighter.Position.X)
            fighter.Facing = FacingDirection.Right;
         else if (opponent.Position.X < fighter.Position.X)
            fighter.Facing = FacingDirection.Left;
      }
   }
}