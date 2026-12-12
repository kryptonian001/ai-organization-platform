# 1. SDK Version Verification

| Component | Version | Evidence |
|---|---:|---|
| OpenAI | 2.14.0 | `src/AI.OpenAI/obj/project.assets.json` |
| Microsoft.Extensions.AI | 10.11.0 | project assets |
| Microsoft.Extensions.AI.OpenAI | 10.11.0 | project assets |
| Microsoft.Extensions.AI.Abstractions | 11.0.1 | project assets |
| Microsoft Agent Framework | 1.28.0 | project assets |
| System.ClientModel | 1.15.0 | project assets |

Verified native capabilities: Chat usage deserialization, IChatClient usage propagation, model/tier propagation, raw-response access, and transport header capture. Unsupported or absent: typed cache-write details, streaming provider request-ID on updates, typed provider expenditure, and official cache-write schema.
