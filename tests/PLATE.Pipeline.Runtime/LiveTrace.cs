using System;
using System.Collections.Generic;

namespace PLATE.Pipeline.Runtime
{
    // Serializable observations taken from the actual game, not simulated outcomes.
    public sealed class ProjectileSnapshot
    {
        public long Generation;
        public long ParentGeneration;
        public int Seed;
        public double MassG;
        public double DiameterMm;
        public double Speed;
        public double X;
        public double Yaw;
        public double[] Position;
        public double[] Direction;
        public string State;
        public string BlockedBy;
        public string DeflectedBy;
        public double EnergyJ => MassG / 2000 * Speed * Speed;
    }

    public sealed class PipelineEvent
    {
        public long Ordinal;
        public long Contact;
        public int Frame;
        public string Kind;
        public string Scope;
        public ProjectileSnapshot In;
        public ProjectileSnapshot Out;
        public string Victim;
        public string Part;
        public string ColliderType;
        public string ColliderId;
        public bool Plate;
        public bool Forward;
        public bool Avoid;
        public bool? Continuation;
        public string Item;
        public string Template;
        public string ArmorMaterial;
        public string BabtMode;
        public string BabtOutcome;
        public double? BodyWorkJ;
        public bool PlateMask;
        public double DurabilityBefore;
        public double DurabilityAfter;
        public double Damage;
        public double? Wound;
        public double? Blunt;
        public double? HealthBefore;
        public double? HealthAfter;
        public double? HealthReturn;
        public bool? Penetrated;
        public double[] Hit;
        public double[] ExpectedPlateOrigin;
        public double? TableSpeed;
        public double? TableMassG;
        public double? TableDiameterMm;
        public string Error;
    }

    public sealed class RuntimeReport
    {
        public int Schema = 1;
        public string Provenance = "original EFT methods + installed PLATE Harmony hooks";
        public string CreatedUtc;
        public string GameAssembly;
        public string ClientAssembly;
        public string GameSha256;
        public string ClientSha256;
        public string GameMvid;
        public string ClientMvid;
        public List<RuntimeResult> Controlled = new List<RuntimeResult>();
        public List<PipelineEvent> Events = new List<PipelineEvent>();
        public List<RuntimeResult> Live = new List<RuntimeResult>();
        public List<string> ObserverErrors = new List<string>();
        public List<string> InstalledProbes = new List<string>();
        public List<string> AbsentOptionalProbes = new List<string>();
        public int DroppedEvents;
    }
}
