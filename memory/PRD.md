# CodeGen AI - Product Requirements Document

## Overview
CodeGen AI is an AI-powered code generation platform that creates complete, working C# projects from natural language prompts. The entire backend is written in C# (.NET 8).

## Original Problem Statement
Build a code generator application with:
- Generate complete, working C# projects from prompts
- Execute generated projects (Console, WinForms, WPF, WebAPI)
- Save generated projects as templates with ratings (1-10)
- Reuse templates for future projects
- Full Universal Decoder support for various file formats

## Tech Stack
- **Frontend**: React.js with Tailwind CSS, Shadcn/UI components
- **Backend**: C# ASP.NET Core (.NET 8)
- **Database**: MySQL (optional, falls back to in-memory)
- **LLM Integration**: Ollama (local) / Emergent LLM Key (fallback)
- **Communication**: REST API + WebSocket

## Core Features

### 1. Project Generation ✅
- Natural language prompt input
- Multi-agent pipeline (Planner → Developer → Tester)
- C# project types: Console, WinForms, WPF, WebAPI, Blazor, Class Library

### 2. Real-time Progress Streaming ✅
- WebSocket connection for live updates
- Agent status indicators
- Live log output during generation

### 3. Code Preview & File Management ✅
- File tree view
- Syntax-highlighted code preview

### 4. Code Execution ✅
- Build and run C# projects
- Compiler error parsing and display
- Auto-fix attempts for build failures

### 5. Project Export ✅
- Download as ZIP
- Build validation with diagnostics
- Includes error reports for failed builds

### 6. Template System ✅
- Save projects as templates (name, description, rating 1-10, tags)
- Filter and sort templates
- Create new jobs from templates
- Persistent file-based storage

### 7. Universal Decoders ✅
- Programming Languages: C#, C++, Java, Python, JS, TypeScript, Rust, Go, etc.
- Markup: HTML, CSS, Markdown, XML, YAML, TOML, LaTeX
- Data Formats: JSON, CSV, Protobuf, Avro, MessagePack, Parquet, BSON
- Natural Language: English, Spanish, French, German, Chinese, Japanese, Arabic
- Media: Audio (MP3, AAC, FLAC, WAV), Video (H.264, H.265, VP9, AV1), Images (PNG, JPEG, GIF, WebP)
- Query Languages: SQL, GraphQL, Regex, XPath, JSONPath
- Low-Level: Assembly, Bytecode, WASM, ELF, PE, Hex/Binary
- AI Outputs: Tokenizer, Embeddings, OCR, Speech-to-Text

## API Endpoints

### Jobs
- `POST /api/jobs` - Create new job
- `GET /api/jobs` - List all jobs
- `GET /api/jobs/{id}` - Get job details
- `GET /api/jobs/{id}/files` - Get all files
- `POST /api/jobs/{id}/extend` - Add features
- `POST /api/jobs/{id}/execute` - Execute code
- `GET /api/jobs/{id}/export` - Download as ZIP
- `GET /api/jobs/{id}/diagnostics` - Build diagnostics
- `POST /api/jobs/{id}/retry-build` - Retry build
- `POST /api/jobs/{id}/save-template` - Save as template

### Templates
- `GET /api/templates` - List templates (filter, sort, paginate)
- `GET /api/templates/{id}` - Get template with files
- `PUT /api/templates/{id}/rating` - Update rating
- `DELETE /api/templates/{id}` - Delete template
- `POST /api/templates/{id}/create-job` - Create job from template

### Decoders
- `GET /api/decoders` - List all decoders
- `POST /api/decode` - Decode content

### System
- `GET /api/health` - Health check
- `WebSocket /api/ws/{jobId}` - Real-time updates

## File Structure
```
/app/
├── backend/                    # C# ASP.NET Core Backend
│   ├── Program.cs              # Main application (~2000 lines)
│   ├── CodeGenApi.csproj       # .NET 8 project file
│   ├── Controllers/
│   │   ├── JobsController.cs   # Job management API
│   │   ├── TemplatesController.cs # Template management API
│   │   └── DecodersController.cs  # Decoder API
│   ├── Decoders/               # Universal Decoders
│   │   ├── ProgrammingLanguages/
│   │   ├── Markup/
│   │   ├── Data/
│   │   ├── Media/
│   │   ├── Query/
│   │   ├── NaturalLanguage/
│   │   ├── LowLevel/
│   │   └── AI/
│   ├── templates/              # Saved project templates
│   ├── .env                    # Environment variables
│   ├── run.sh                  # Linux startup script
│   └── start.bat               # Windows startup script
├── frontend/                   # React Frontend
│   ├── src/
│   │   ├── App.js              # Main component
│   │   └── components/ui/      # Shadcn components
│   └── .env
└── memory/
    └── PRD.md                  # This file
```

## Running the Application

### Prerequisites
- .NET 8 SDK
- Node.js 18+
- MySQL (optional)
- Ollama (optional, for local LLM)

### Backend (C#)
```bash
cd /app/backend
dotnet restore
dotnet run
# Runs on http://localhost:8001
```

### Frontend (React)
```bash
cd /app/frontend
yarn install
yarn start
# Runs on http://localhost:3000
```

## Environment Variables
- `EMERGENT_LLM_KEY` - LLM API key for code generation
- `OLLAMA_URL` - Ollama server URL (default: http://localhost:11434)
- `MYSQL_HOST`, `MYSQL_PORT`, `MYSQL_USER`, `MYSQL_PASSWORD`, `MYSQL_DATABASE` - Database config

## Status
- ✅ All Python code removed
- ✅ Full C# backend implementation
- ✅ Template system implemented
- ✅ All decoders implemented
- ✅ Frontend working

## Notes
- This environment requires .NET 8 runtime to run the backend
- The frontend can connect to any backend URL via `REACT_APP_BACKEND_URL`
- Templates are stored in `/app/backend/templates/` as JSON files
