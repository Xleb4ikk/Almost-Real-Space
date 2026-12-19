// Minimal stand-ins for the planet-surface content types that SystemBlueprint /
// OrbitingBody mention but the Gravity Stand probe does not use.
using System;

namespace Galilego.Universe
{
    public sealed class AtmosphereProfile
    {
        public double TopAltitudeMeters;
        public double ScaleHeightMeters;
        public double SeaLevelDensityKgPerCubicMeter;
    }
    public sealed class CloudProfile { }
    public sealed class TerrainProfile { }
    public sealed class TerrainModifier { }
    public interface ITerrainModel { }
    public sealed class HeightfieldTerrain : ITerrainModel
    {
        public static HeightfieldTerrain FromProfile(TerrainProfile profile, int seed) { return null; }
        public void SetModifiers(TerrainModifier[] modifiers, double radius) { }
    }
}
