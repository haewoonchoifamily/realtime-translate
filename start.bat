@echo off
chcp 65001 >nul
title PPT Subtitle
node "%~dp0server.js"
if errorlevel 1 pause
