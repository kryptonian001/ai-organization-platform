# 4. Metadata Loss Assessment

Missing usage, explicit null usage, missing cached/reasoning details, and explicit zero are distinct. Absent fields remain absent/unknown; they are not converted to zero. Malformed values are retained or throw according to exact SDK behavior and are never converted into ordinary billed input.

Reasoning metadata is verified at the SDK and IChatClient boundaries. The organization usage contract does not persist it.

Cache-write metadata remains unsupported: the synthetic field is extension-only, absent official verification, and not promoted through typed SDK or M.E.AI usage fields.

Streaming request-ID correlation remains deferred. The application records only independent internal GUID request identities.
