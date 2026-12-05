using System;
using System.Collections.Generic;
using System.Text;

namespace Organization.Contracts.Models.Delegation;

public sealed record DelegationRequest(
    string Objective
);
