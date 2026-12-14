# RecruitAI: AI Recruitment Assistant

Ranks resumes against a job description using **embeddings, vector search and an LLM**, then explains each match: fit score, strengths, gaps and suggested interview questions. You can also ask questions across all candidates, answered with **RAG** (retrieval-augmented generation).

**Live demo:** https://sumitnikam3.github.io/ai-recruitment-assistant/
**API:** ASP.NET Core 8 on Render · **Frontend:** Angular 20 on GitHub Pages

> The demo job uses six **synthetic** resumes (fictional people). Jobs and resumes that visitors upload are deleted automatically after 24 hours.

## Features

- **Demo job ready to try:** Click *Rank candidates with AI* and see scored, explained results.
- **Create your own job:** Paste a job description, upload PDF/TXT resumes (or paste text), and rank them.
- **AI fit score (0-100)** with a summary, strengths, gaps and 3 interview questions per candidate.
- **Semantic similarity** from vector search, shown next to the LLM score.
- **Ask AI:** "Who has the most Angular experience?" The answer is grounded in the most relevant resumes and names its sources.

## Architecture

```
Angular 20 (GitHub Pages)
   │  REST (HttpClient, RxJS)
   ▼
ASP.NET Core 8 minimal API (Docker on Render)
   ├─ PdfPig ─────────────── extract text from PDF resumes
   ├─ Gemini embeddings ──── 768-dim vectors (gemini-embedding-001)
   ├─ MongoDB Atlas ──────── jobs, candidates, $vectorSearch (cosine, filtered by jobId), TTL cleanup
   └─ Gemini LLM ─────────── structured JSON analysis + RAG answers
```

### How the ranking works

1. **Embed:** The job description is embedded as a *query* and each resume as a *document*.
2. **Retrieve:** MongoDB Atlas `$vectorSearch` returns the most similar resumes for that job (a `filter` on `jobId`). If the vector index is still building, the API falls back to cosine similarity in memory, so the demo never breaks.
3. **Analyze:** The top 8 candidates are reviewed by Gemini using a strict `responseSchema` (JSON), so the output is always typed and parseable. Results are **cached** in MongoDB, so a second ranking is instant and uses no AI quota.
4. **Sort:** By AI score, then by semantic similarity.

### Responsible-AI and safety choices

- The prompt tells the model to **ignore personal attributes** (name, gender, age, religion, caste, nationality) and to judge only job-relevant evidence.
- **Prompt-injection defense:** Resumes are treated as untrusted data, and the model is told to ignore instructions inside them.
- **Free-quota protection:**
  - Per-IP rate limits (`Microsoft.AspNetCore.RateLimiting`).
  - Limits on upload size, file count and text length.
  - CORS restricted to the frontend.
- **Graceful degradation:** If the AI quota runs out mid-ranking, candidates are still ranked by similarity and the UI shows a notice.
- **Privacy:** Visitor data has an `expiresAt` date, and a **MongoDB TTL index** deletes it after 24 hours.

## Project structure

```
backend/
  src/RecruitAI.Api/
    Domain/        Job, Candidate, MatchAnalysis, DTOs
    Data/          IJobStore/ICandidateStore, MongoStore (Atlas Vector Search), InMemoryStore
    Services/      RecruitmentService (business logic), GeminiAiService, ResumeTextExtractor
    Endpoints/     Minimal API endpoints
    Seed/          Synthetic demo job + resumes
  tests/RecruitAI.Api.Tests/   xUnit + WebApplicationFactory with a fake AI service
frontend/          Angular 20 standalone app (signals, new control flow)
.github/workflows/ Backend tests + GitHub Pages deployment
```

## API

| Method | Route | Description |
|---|---|---|
| GET | `/api/jobs/samples` | Demo jobs |
| POST | `/api/jobs` | Create a job `{ title, description }` |
| GET | `/api/jobs/{id}` | Job details |
| GET | `/api/jobs/{id}/candidates` | Candidates of a job |
| POST | `/api/jobs/{id}/candidates/upload` | Upload PDF/TXT resumes (multipart, field `files`) |
| POST | `/api/jobs/{id}/candidates` | Add pasted resume `{ name, resumeText }` |
| DELETE | `/api/jobs/{id}/candidates/{candidateId}` | Remove a candidate |
| POST | `/api/jobs/{id}/rank` | Rank candidates with AI |
| POST | `/api/jobs/{id}/ask` | Ask a question about the candidates `{ question }` |

## Run locally

**Backend** (works without MongoDB, using in-memory storage):

```bash
cd backend/src/RecruitAI.Api
dotnet user-secrets init
dotnet user-secrets set GEMINI_API_KEY "<key from https://aistudio.google.com/apikey>"
# optional: dotnet user-secrets set MONGODB_URI "<Atlas connection string>"
dotnet run --urls http://localhost:5000
```

**Frontend:**

```bash
cd frontend
npm install
npm start   # http://localhost:4200 talks to http://localhost:5000
```

**Tests:**

```bash
cd backend && dotnet test
```

## Configuration

| Variable | Purpose | Default |
|---|---|---|
| `GEMINI_API_KEY` | Google AI Studio key | none (required) |
| `MONGODB_URI` | Atlas connection string; if empty, in-memory storage is used | none |
| `MONGODB_DATABASE` | Database name | `recruitai` |
| `GEMINI_MODEL` | Chat model | `gemini-3.5-flash-lite` |
| `GEMINI_EMBEDDING_MODEL` | Embedding model | `gemini-embedding-001` |
| `EMBEDDING_DIMENSIONS` | Vector size (must match the Atlas index) | `768` |
| `ALLOWED_ORIGINS` | CORS origins | portfolio + localhost |

## Notes

- This is a portfolio demo, not a hiring tool: AI scores can be wrong, and real hiring decisions need human review.
- The API runs on Render's free tier, which sleeps after 15 minutes of inactivity. The first request can take about a minute.

---

Built by [Sumit Nikam](https://sumitnikam3.github.io) · C# · .NET 8 · ASP.NET Core · Angular · MongoDB Atlas Vector Search · Google Gemini · Docker · GitHub Actions
