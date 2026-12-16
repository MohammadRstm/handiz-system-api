namespace ID_Indetails.api.Enums;

/// <summary>A fact the workload rules read about someone: a sign of load, a sign of room, or what holds room back.</summary>
public enum WorkloadSignKind
{
    /// <summary>A sign of load (hard): overtime in the last 4 weeks at the threshold or more. Design.</summary>
    Overtime,

    /// <summary>A sign of load (hard): active sites at the hard threshold or more. Execution.</summary>
    ManySites,

    /// <summary>A sign of load: active sites at the threshold or more, below the hard one. Execution.</summary>
    Sites,

    /// <summary>A sign of load: a requirement assigned to them is past its deadline.</summary>
    Overdue,

    /// <summary>A sign of load: several requirements, or several of their projects or sites, due in the next 2 weeks.</summary>
    DueSoon,

    /// <summary>A sign of load: many projects worked on in the last 2 weeks. Design.</summary>
    Spread,

    /// <summary>Room: logged under the room share of the hours there were to log in the last 4 weeks. Design.</summary>
    UnderHours,

    /// <summary>Room: at most one project or site, with nothing due in the next 2 weeks.</summary>
    FewCommitments,

    /// <summary>Holds room back: off for several working days in the next 2 weeks.</summary>
    Away,

    /// <summary>Too few hours to log in the last 4 weeks for their pace to say anything. Design.</summary>
    LimitedHistory,
}
