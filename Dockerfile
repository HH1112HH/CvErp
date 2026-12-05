# CV ERP — image ứng dụng web (4.3). Build nhiều tầng: SDK biên dịch, runtime ASP.NET chạy, user không phải root.
# Dùng qua docker-compose.yml (kèm SQL Server Express miễn phí); xem README mục "Chạy bằng Docker Compose".

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore trước để cache layer khi chỉ đổi mã nguồn.
COPY src/CvErp.Domain/CvErp.Domain.csproj src/CvErp.Domain/
COPY src/CvErp.Infrastructure/CvErp.Infrastructure.csproj src/CvErp.Infrastructure/
COPY src/CvErp.Web/CvErp.Web.csproj src/CvErp.Web/
RUN dotnet restore src/CvErp.Web/CvErp.Web.csproj

COPY src/ src/
RUN dotnet publish src/CvErp.Web/CvErp.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app .
# Script 17 view báo cáo: ứng dụng tự áp khi khởi động (Database:ReportingViewsScript), không cần sqlcmd.
COPY database/views/00_create_views.sql /app/database/00_create_views.sql

# Thư mục ghi được cho user "app" của image (volume rỗng mount vào sẽ kế thừa quyền này).
RUN mkdir -p /app/keys /app/App_Data/attachments && chown -R app:app /app/keys /app/App_Data

USER app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "CvErp.Web.dll"]
