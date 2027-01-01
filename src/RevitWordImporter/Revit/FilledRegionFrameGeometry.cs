using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace RevitWordImporter.Revit
{
    internal sealed class FilledRegionFrameBounds
    {
        public readonly double Left;
        public readonly double Right;
        public readonly double Bottom;
        public readonly double Top;
        public readonly double Elevation;

        public FilledRegionFrameBounds(double left, double right, double bottom, double top, double elevation)
        {
            Left = left;
            Right = right;
            Bottom = bottom;
            Top = top;
            Elevation = elevation;
        }

        public double Width
        {
            get { return Right - Left; }
        }

        public double Height
        {
            get { return Top - Bottom; }
        }
    }

    /// <summary>
    /// Keeps the Phase 0b contract deliberately simple: it creates one
    /// rectangular loop and subsequently reads its true boundary extents back
    /// from Revit.  No family parameters or numeric resize dialog are used.
    /// </summary>
    internal static class FilledRegionFrameGeometry
    {
        private const double MinimumExtentFeet = 0.0001;

        public static IList<CurveLoop> CreateRectangle(XYZ topLeft, double width, double height)
        {
            XYZ topRight = new XYZ(topLeft.X + width, topLeft.Y, topLeft.Z);
            XYZ bottomRight = new XYZ(topLeft.X + width, topLeft.Y - height, topLeft.Z);
            XYZ bottomLeft = new XYZ(topLeft.X, topLeft.Y - height, topLeft.Z);

            CurveLoop loop = new CurveLoop();
            loop.Append(Line.CreateBound(topLeft, topRight));
            loop.Append(Line.CreateBound(topRight, bottomRight));
            loop.Append(Line.CreateBound(bottomRight, bottomLeft));
            loop.Append(Line.CreateBound(bottomLeft, topLeft));

            IList<CurveLoop> loops = new List<CurveLoop>();
            loops.Add(loop);
            return loops;
        }

        public static bool TryReadBounds(FilledRegion frame, out FilledRegionFrameBounds bounds)
        {
            bounds = null;
            if (frame == null)
            {
                return false;
            }

            IList<CurveLoop> loops = frame.GetBoundaries();
            if (loops == null || loops.Count == 0)
            {
                return false;
            }

            double left = Double.MaxValue;
            double right = Double.MinValue;
            double bottom = Double.MaxValue;
            double top = Double.MinValue;
            double elevationTotal = 0.0;
            int pointCount = 0;

            foreach (CurveLoop loop in loops)
            {
                foreach (Curve curve in loop)
                {
                    XYZ start = curve.GetEndPoint(0);
                    XYZ end = curve.GetEndPoint(1);
                    IncludePoint(start, ref left, ref right, ref bottom, ref top, ref elevationTotal, ref pointCount);
                    IncludePoint(end, ref left, ref right, ref bottom, ref top, ref elevationTotal, ref pointCount);
                }
            }

            if (pointCount == 0 || right - left <= MinimumExtentFeet || top - bottom <= MinimumExtentFeet)
            {
                return false;
            }

            bounds = new FilledRegionFrameBounds(left, right, bottom, top, elevationTotal / pointCount);
            return true;
        }

        private static void IncludePoint(
            XYZ point,
            ref double left,
            ref double right,
            ref double bottom,
            ref double top,
            ref double elevationTotal,
            ref int pointCount)
        {
            left = Math.Min(left, point.X);
            right = Math.Max(right, point.X);
            bottom = Math.Min(bottom, point.Y);
            top = Math.Max(top, point.Y);
            elevationTotal += point.Z;
            pointCount++;
        }
    }
}
