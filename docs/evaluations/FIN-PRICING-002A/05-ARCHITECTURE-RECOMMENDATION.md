# 5. Architecture Recommendation

Keep no production activation or contract changes in R2. Use the existing test-only synthetic transport for deterministic evaluation. A future implementation should:

1. Capture the provider `x-request-id` header at the transport/pipeline boundary.
2. Add only explicitly verified provider response fields to a future application metadata contract.
3. Preserve unknown/cancelled/failed states independently from explicit zero.
4. Correlate provider requests to application execution and assignment identities.
5. Preserve streaming ambiguity instead of combining independent usage reports.
6. Continue using keyed employee IChatClient composition and MAF tool-loop correlation.
