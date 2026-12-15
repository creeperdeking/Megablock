namespace Megablock;

// Only the benchmark and tests may override the live contract policy.
internal sealed partial class EmploymentCandidates
{
    [ThreadStatic] internal static (int Target,bool Complete)? Override;
    static partial void Study(ref int target,ref bool complete)
    {
        if (Override is {} policy) (target,complete)=policy;
    }
}
