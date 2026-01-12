#!/bin/bash

# AI Code Generator - C# Backend Startup Script
# Starts the C# ASP.NET Core backend on port 8001

echo "🚀 Starting AI Code Generator (C# Backend)..."

# Set up .NET environment
export DOTNET_ROOT=/opt/dotnet
export PATH=$PATH:/opt/dotnet
export HOME="/root"
export DOTNET_CLI_HOME="/root"

# Load backend environment variables
cd /app/backend
if [ -f .env ]; then
    export $(grep -v '^#' .env | xargs)
fi

# Build if needed
echo "🔨 Building C# project..."
dotnet build -c Release

# Start C# Backend
echo "⚙️  Starting Backend (C# on port 8001)..."
echo ""

# Run the C# backend
exec dotnet run --project /app/backend/CodeGenApi.csproj -c Release --no-build
