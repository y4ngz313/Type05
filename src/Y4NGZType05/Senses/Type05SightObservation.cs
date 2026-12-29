using System;

namespace Y4NGZType05
{
    /// <summary>
    /// Builds a sight sample from what the host reads in the world, in three steps: the view (distance and angles),
    /// the lines, then light, posture and speed. A step that takes world numbers refuses a non-finite one, so a sample
    /// it completes holds finite values only.
    /// </summary>
    internal static class Type05SightObservation
    {
        /// <summary>
        /// The view of the player's body centre from the robot's eye: Distance in metres, GazeAngle from the gaze
        /// direction and BodyAngle from the body forward to the eye-to-centre direction, 3D angles in degrees (0 for a
        /// direction without length). False when a coordinate or the distance is not finite.
        /// </summary>
        public static bool TryView(Type05Point eye, float gazeX, float gazeY, float gazeZ, float forwardX, float forwardY, float forwardZ,
            Type05Point centre, bool chasedTarget, out Type05SightSample sample)
        {
            sample = default;
            if (!Finite(eye) || !Finite(centre) || !Finite(gazeX, gazeY, gazeZ) || !Finite(forwardX, forwardY, forwardZ))
            {
                return false;
            }

            float dx = centre.X - eye.X;
            float dy = centre.Y - eye.Y;
            float dz = centre.Z - eye.Z;
            float distance = Type05Point.Distance(eye, centre);
            if (!float.IsFinite(distance))
            {
                return false;
            }

            sample.Distance = distance;
            sample.GazeAngle = Angle(gazeX, gazeY, gazeZ, dx, dy, dz);
            sample.BodyAngle = Angle(forwardX, forwardY, forwardZ, dx, dy, dz);
            sample.ChasedTarget = chasedTarget;
            return true;
        }

        /// <summary>
        /// Sets the two lines from vanilla's answers. A player vanilla's sight hides (hiddenByVanilla) has neither
        /// line, whatever the centre line found, so the centre line never restores a player vanilla hides.
        /// </summary>
        public static void SetLines(ref Type05SightSample sample, bool hiddenByVanilla, bool eyeLineClear, bool centreLineClear)
        {
            sample.EyeLineClear = !hiddenByVanilla && eyeLineClear;
            sample.CentreLineClear = !hiddenByVanilla && centreLineClear;
        }

        /// <summary>
        /// Worn gear that hides its wearer from machines. It is asked only about a finished sample that fills the
        /// gauge or that the verify and the hunt would count as seen, because every ask spends the gear's battery;
        /// a yes takes both lines, as for a player vanilla's sight hides. True when it hid the player.
        /// </summary>
        public static bool HideByGear<TPlayer>(ref Type05SightSample sample, in Type05SensesSettings settings, TPlayer player,
            Func<TPlayer, bool> gearHides)
        {
            bool seen = Type05Sight.Rate(sample, settings, out _) > 0f || Type05Sight.Visible(sample, settings);
            if (!seen || !gearHides(player))
                return false;

            SetLines(ref sample, true, false, false);
            return true;
        }

        /// <summary>Sets the light (0 to 1), the posture and the horizontal speed in m/s; false when lit or the speed is not finite.</summary>
        public static bool TryFinish(ref Type05SightSample sample, float lit, bool crouching, float horizontalSpeed)
        {
            if (!float.IsFinite(lit) || !float.IsFinite(horizontalSpeed))
            {
                return false;
            }

            sample.Lit = lit;
            sample.Crouching = crouching;
            sample.HorizontalSpeed = horizontalSpeed;
            return true;
        }

        /// <summary>
        /// The speed in m/s seen from above between a player's feet at previousTime and now. False when a point or the
        /// time between is not finite, or no time passed.
        /// </summary>
        public static bool TryPlanarSpeed(Type05Point previous, double previousTime, Type05Point current, double now, out float speed)
        {
            speed = 0f;
            double elapsed = now - previousTime;
            if (!Finite(previous) || !Finite(current) || !double.IsFinite(elapsed) || elapsed <= 0.0)
            {
                return false;
            }

            speed = (float)(Type05Point.PlanarDistance(previous, current) / elapsed);
            return float.IsFinite(speed);
        }

        public static bool Finite(Type05Point point) => Finite(point.X, point.Y, point.Z);

        private static bool Finite(float x, float y, float z) => float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);

        // The angle in degrees, 0 to 180, between two directions; 0 when either has no length.
        private static float Angle(float ax, float ay, float az, float bx, float by, float bz)
        {
            double cx = (double)ay * bz - (double)az * by;
            double cy = (double)az * bx - (double)ax * bz;
            double cz = (double)ax * by - (double)ay * bx;
            double dot = (double)ax * bx + (double)ay * by + (double)az * bz;
            return (float)(Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), dot) * (180.0 / Math.PI));
        }
    }
}
