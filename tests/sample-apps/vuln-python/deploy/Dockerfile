# Dockerfile yang sengaja menyalahi praktik baik (target fixture misconfiguration).
FROM python:3.8
ADD . /app
WORKDIR /app
RUN pip install -r requirements.txt
EXPOSE 22
CMD ["python", "src/inventory.py"]
