# X-Zone

Book courts, tables, grounds and spaces. Includes **Xyra**, the AI voice assistant.

## Folders

| Folder | What it is |
|---|---|
| `frontend/` | Angular website |
| `backend/XZone.Api/` | ASP.NET Core 8 API (open `backend/XZone.sln` in Visual Studio) |
| `backend/assistant/` | Xyra's panel and floating button, served by the API |

## Run locally

Backend (needs the .NET 8 SDK and SQL Server). Create `backend/XZone.Api/appsettings.Development.json` with your
database connection under `ConnectionStrings:SqlServer`; it is never committed.

```powershell
dotnet run --project backend/XZone.Api
```

Frontend (needs Node.js, only for building the website):

```powershell
cd frontend
```

```powershell
npm install
```

```powershell
npm start
```

## Publish

- Backend: `dotnet publish backend/XZone.Api -c Release` (includes Xyra).
- Frontend: `npm run build` inside `frontend/`; deploy the files from `frontend/dist`.

Xyra's Google Gemini key and on/off switch are set in **Admin → Integrations → Xyra**.
