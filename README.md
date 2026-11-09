# AgritechPortal

An ASP.NET Core agritech portal for managing farms and greenhouses, monitoring sensors, assisting growers, and supporting operational decisions.

The main workflow is: **operator setup → sensor-device registration and reading ingestion → zone-level AI recommendations and chat guidance**. Recommendations and operational records are persisted for follow-up.

---

## Features

- **Authentication & access** – operator sign-in and account management
- **Farm setup** – configure farms, greenhouses and zones, and the operators who manage them
- **Farm monitoring** – sensor endpoints that accept telemetry, with readings recorded per sensor
- **Grower intelligence**
  - AI-generated recommendations per zone
  - Grower chat assistant with farm context
  - Harvest forecast, using weather data
  - Plant care lookup
- **Operations & insights** – automation control, farm reports and actuator management

## Architecture

```
Farm Operator
 ├─ authenticates ───────► Authentication      (AuthController)
 ├─ configures farm ─────► Farm Setup          (SetupController) ─► Farm ─► Greenhouses & Zones, Operator
 ├─ submits telemetry ───► Sensor Endpoints ─► Sensor Ingestion ─► Sensor Readings
 └─ asks questions ──────► Grower Chat         (ChatController) ─► AI Assistant
                                                                   ├─ Weather Data
                                                                   ├─ Plant Care Lookup (PerenualService)
                                                                   └─ Farm context (database)

Recommendation API ─► AI Decisions ─► Recommendations
Harvest Forecast   ─► AI Decisions, Weather Data

Automation Control / Farm Reports / Actuator Management ─► Agritech Database
```

All subsystems read from and write to a single **Agritech Database**.

> **Note:** The architecture was derived from the source index and excerpts. Some controller-to-service links are unverified and should be treated as indicative rather than confirmed calls.

## Tech stack

| Layer | Technology |
|-------|------------|
| Web app | ASP.NET Core (C#) |
| AI / weather logic | Python (FastAPI microservice, `ai_engine.py`) |
| Database | PostgreSQL via Entity Framework Core (`AppDbContext`) |
| External services | Weather data, plant care lookup (Perenual), LLM chat provider |

## Project structure

```
AgritechPortal/
├── Controllers/     # AuthController, SetupController, ChatController, ...
├── Models/          # Farm, Greenhouse, Operator, SensorReading, Recommendation, ...
├── Services/        # AiAssistantService, PerenualService, ...
├── wwwroot/         # Static frontend
├── ai_engine.py     # Python AI service (FastAPI)
└── appsettings.json
```

## Getting started

### Prerequisites

- .NET SDK (matching the project's target framework)
- Python 3.10+
- PostgreSQL

### 1. Configure

Set your connection string and API keys using user secrets or environment variables. **Never commit keys to source control.**

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your-postgres-connection-string>"
dotnet user-secrets set "Gemini:ApiKey" "<your-key>"
dotnet user-secrets set "Perenual:ApiKey" "<your-key>"
```

### 2. Run the AI engine

```bash
python -m venv .venv
source .venv/bin/activate        # Windows: .venv\Scripts\activate
pip install fastapi uvicorn
uvicorn ai_engine:app --port 8000
```

### 3. Run the web app

```bash
dotnet restore
dotnet ef database update
dotnet run
```

The app runs on `http://localhost:5030` and calls the AI engine on port `8000`.

## Roadmap

- [ ] Consolidate duplicate authentication/operator models and strengthen password hashing and reset flow
- [ ] Remove dead code and hardcoded secrets from the AI service
- [ ] Move database to a shared, cloud-hosted instance
- [ ] Add automated tests and CI

## Contributors

- Clivinio Marcus
- Kiano York
- Hasinia Salamo
- Brandon Sandra
- Paton Firmin

## License

Private repository. Code available on request.
