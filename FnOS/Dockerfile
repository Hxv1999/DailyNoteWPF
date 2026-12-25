# 每日速记 Web 版 —— 基于 Python 官方镜像，零第三方依赖
FROM python:3.11-alpine

ENV PYTHONUNBUFFERED=1 \
    NOTE_DATA_DIR=/data \
    NOTE_PORT=8765

WORKDIR /app
COPY app/server/ /app/

# 数据卷：笔记 JSON 与 settings.json 持久化到 NAS
VOLUME ["/data"]

EXPOSE 8765

HEALTHCHECK --interval=30s --timeout=5s --retries=3 \
  CMD python -c "import urllib.request;urllib.request.urlopen('http://127.0.0.1:8765/api/health')" || exit 1

CMD ["python", "/app/server.py"]
