-- CodeGen AI Database Setup for XAMPP/MySQL
-- Run this in phpMyAdmin if you want to create the database manually

CREATE DATABASE IF NOT EXISTS codegen_db 
CHARACTER SET utf8mb4 
COLLATE utf8mb4_unicode_ci;

USE codegen_db;

CREATE TABLE IF NOT EXISTS jobs (
    id VARCHAR(36) PRIMARY KEY,
    prompt TEXT NOT NULL,
    framework VARCHAR(100),
    parent_job_id VARCHAR(36),
    original_prompt TEXT,
    status VARCHAR(20) NOT NULL DEFAULT 'Pending',
    files LONGTEXT,
    logs LONGTEXT,
    current_agent VARCHAR(50),
    current_task VARCHAR(255),
    error TEXT,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    completed_at DATETIME,
    INDEX idx_status (status),
    INDEX idx_created (created_at)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
