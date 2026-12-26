@echo off
chcp 65001 >nul
cd /d "%~dp0"
set LOG=%~dp0个人配置\运行记录\open-diag.log
echo 正在诊断“打开课程”，日志：%LOG%
PCS5.exe --open-diag https://mooc1.chaoxing.com/ "%LOG%"
echo 完成后会自动打开日志所在文件夹。
explorer.exe "%~dp0个人配置\运行记录"
pause
