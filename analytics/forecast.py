#!/usr/bin/env python
"""3.1 - Du bao san luong thang bang SARIMA va ghi ket qua vao SQL Server.

Mac dinh doc 24 thang lich su tu view vw_OutputMonthly, backtest holdout 6
thang de tinh MAE/MAPE/RMSE, fit lai toan bo chuoi va du bao 6 thang tiep
theo cho tung san pham. Ket qua duoc ghi vao ForecastRuns/ForecastResults de
Power BI doc qua view vw_ForecastMonthly.

Vi du:
    python analytics/forecast.py --server ".\\SQLEXPRESS" --database CvErp
    python analytics/forecast.py --input-csv history.csv --output out.csv --no-db
"""

from __future__ import annotations

import argparse
import calendar
import csv
import datetime as dt
import math
import sys
import warnings
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import pandas as pd
from statsmodels.tsa.statespace.sarimax import SARIMAX

warnings.filterwarnings("ignore")

MODEL_NAME = "SARIMA(0,1,1)(0,1,1,12)+Tết"
NAIVE_NAME = "SeasonalNaive+Tết"
DEFAULT_HISTORY_MONTHS = 24
MIN_SARIMA_MONTHS = 18
TET_LOST_WORKING_DAYS = 5
POST_TET_FACTOR = 0.97

# Ngày mùng 1 Tết Nguyên Đán (giờ Việt Nam) 2024–2040. Giữ đồng bộ với
# DbSeeder.History.cs; ngoài phạm vi dùng 10/02 làm mặc định.
TET_DATES = {
    2024: dt.date(2024, 2, 10),
    2025: dt.date(2025, 1, 29),
    2026: dt.date(2026, 2, 17),
    2027: dt.date(2027, 2, 6),
    2028: dt.date(2028, 1, 26),
    2029: dt.date(2029, 2, 13),
    2030: dt.date(2030, 2, 3),
    2031: dt.date(2031, 1, 23),
    2032: dt.date(2032, 2, 11),
    2033: dt.date(2033, 1, 31),
    2034: dt.date(2034, 2, 19),
    2035: dt.date(2035, 2, 8),
    2036: dt.date(2036, 1, 28),
    2037: dt.date(2037, 2, 15),
    2038: dt.date(2038, 2, 4),
    2039: dt.date(2039, 1, 24),
    2040: dt.date(2040, 2, 12),
}


@dataclass
class ProductSeries:
    item_id: int | None
    code: str
    name: str
    unit: str
    series: pd.Series


@dataclass
class ProductForecast:
    item_id: int | None
    code: str
    name: str
    unit: str
    mae: float
    mape: float
    rmse: float
    holdout: int
    months: list[dt.date]
    quantities: list[float]
    lowers: list[float]
    uppers: list[float]
    model: str


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="SARIMA forecast for CvErp production output")
    parser.add_argument("--server", default=r".\SQLEXPRESS", help="SQL Server instance")
    parser.add_argument("--database", default="CvErp", help="Database name")
    parser.add_argument("--driver", default=None, help="ODBC driver name (auto-detect if omitted)")
    parser.add_argument("--input-csv", type=Path, default=None,
                        help="CSV dau vao thay cho database (ProductCode,ProductName,PeriodStart,GoodQuantity)")
    parser.add_argument("--output", type=Path, default=None, help="CSV ket qua (mac dinh artifacts/forecast.csv)")
    parser.add_argument("--horizon", type=int, default=6, help="So thang du bao")
    parser.add_argument("--holdout", type=int, default=6, help="So thang backtest")
    parser.add_argument("--history", type=int, default=DEFAULT_HISTORY_MONTHS, help="So thang lich su dung de fit")
    parser.add_argument("--as-of", type=str, default=None, help="Thang bat dau du bao YYYY-MM-DD (de test/reproduce)")
    parser.add_argument("--no-db", action="store_true", help="Khong ghi database, chi xuat CSV")
    return parser.parse_args()


def month_start(value: dt.date) -> dt.date:
    return dt.date(value.year, value.month, 1)


def add_months(value: dt.date, months: int) -> dt.date:
    index = value.year * 12 + (value.month - 1) + months
    return dt.date(index // 12, index % 12 + 1, 1)


def working_days(month: dt.date) -> int:
    days = calendar.monthrange(month.year, month.month)[1]
    return sum(1 for day in range(1, days + 1)
               if dt.date(month.year, month.month, day).weekday() < 5)


def tet_factor(month: dt.date) -> float:
    """Hệ số sản xuất của tháng theo ngày Tết thực tế (tháng 1 hoặc tháng 2)."""
    tet = TET_DATES.get(month.year, dt.date(month.year, 2, 10))
    if tet.year == month.year and tet.month == month.month:
        days = working_days(month)
        return max(0.5, (days - TET_LOST_WORKING_DAYS) / days) if days else 1.0
    previous = add_months(month, -1)
    if tet.year == previous.year and tet.month == previous.month:
        return POST_TET_FACTOR
    return 1.0


def tet_adjusted(series: pd.Series) -> tuple[pd.Series, pd.Series]:
    """Tách yếu tố Tết khỏi chuỗi để SARIMA học mùa vụ nền."""
    factors = pd.Series(
        [tet_factor(index.date()) for index in series.index],
        index=series.index,
        dtype=float,
    )
    return series / factors, factors


def connect(server: str, database: str, driver: str | None):
    import pyodbc

    available = pyodbc.drivers()
    if driver is None:
        for candidate in ("ODBC Driver 18 for SQL Server", "ODBC Driver 17 for SQL Server", "SQL Server"):
            if candidate in available:
                driver = candidate
                break
        else:
            raise SystemExit("Khong tim thay ODBC driver cho SQL Server.")
    connection_string = (
        f"DRIVER={{{driver}}};SERVER={server};DATABASE={database};"
        "Trusted_Connection=yes;TrustServerCertificate=yes;"
    )
    return pyodbc.connect(connection_string, timeout=30)


def load_from_database(connection, as_of: dt.date, history_months: int) -> list[ProductSeries]:
    query = """
        SELECT ItemId, ProductCode, ProductName, Unit, PeriodStart, GoodQuantity
        FROM dbo.vw_OutputMonthly
        WHERE PeriodStart < ?
        ORDER BY ProductCode, PeriodStart
    """
    frame = pd.read_sql(query, connection, params=[as_of])
    if frame.empty:
        raise SystemExit("Khong co du lieu san luong de du bao.")
    return build_series(frame, history_months, with_item_id=True, as_of=as_of)


def load_from_csv(path: Path, as_of: dt.date, history_months: int) -> list[ProductSeries]:
    frame = pd.read_csv(path)
    required = {"ProductCode", "ProductName", "PeriodStart", "GoodQuantity"}
    missing = required - set(frame.columns)
    if missing:
        raise SystemExit(f"CSV thieu cot: {', '.join(sorted(missing))}")
    if "Unit" not in frame.columns:
        frame["Unit"] = "kg"
    if "ItemId" not in frame.columns:
        frame["ItemId"] = None
    frame["ItemId"] = frame["ItemId"].astype("Int64")
    frame["PeriodStart"] = pd.to_datetime(frame["PeriodStart"])
    frame = frame[frame["PeriodStart"] < pd.Timestamp(as_of)]
    return build_series(frame, history_months, with_item_id=False, as_of=as_of)


def build_series(frame: pd.DataFrame, history_months: int, with_item_id: bool,
                 as_of: dt.date) -> list[ProductSeries]:
    frame = frame.copy()
    frame["PeriodStart"] = pd.to_datetime(frame["PeriodStart"])
    last_month = pd.Timestamp(add_months(as_of, -1))
    products: list[ProductSeries] = []
    for (code, name, unit), group in frame.groupby(["ProductCode", "ProductName", "Unit"], sort=True):
        series = (
            group.set_index("PeriodStart")["GoodQuantity"]
            .astype(float)
            .sort_index()
        )
        # Dự báo luôn gán nhãn từ tháng as_of, nên chuỗi phải kết thúc đúng tháng liền trước;
        # thiếu tháng cuối thì SARIMA dự báo lệch một tháng so với nhãn → bỏ qua sản phẩm.
        if series.empty or series.index.max() < last_month:
            print(f"  ! Bo qua {code}: thieu san luong thang {last_month:%m/%Y} (thang cuoi truoc as_of).")
            continue
        # Tháng thiếu ở giữa chuỗi (nếu có) được điền để SARIMA không nhận NaN;
        # dữ liệu seed hiện tại luôn đủ 24 tháng nên bước này chỉ là phòng ngừa.
        series = series.asfreq("MS").ffill()
        if series.isna().any():
            print(f"  ! Bo qua {code}: khong co du lieu san luong.")
            continue
        series = series.tail(history_months)
        if len(series) < 13:
            print(f"  ! Bo qua {code}: chi co {len(series)} thang du lieu.")
            continue
        item_id = None
        if with_item_id:
            item_id = int(group["ItemId"].iloc[0])
        products.append(ProductSeries(item_id, code, name, unit, series))
    if not products:
        raise SystemExit("Khong co san pham nao du du lieu (can toi thieu 13 thang).")
    return products


def forecast_product(product: ProductSeries, horizon: int, holdout: int, as_of: dt.date) -> ProductForecast:
    series = product.series
    adjusted, factors = tet_adjusted(series)
    used_holdout = max(1, min(holdout, len(series) - 13))
    train, test = adjusted[:-used_holdout], adjusted[-used_holdout:]
    test_factors = factors.iloc[-used_holdout:].to_numpy(dtype=float)

    backtest_model = MODEL_NAME
    try:
        if len(train) < MIN_SARIMA_MONTHS:
            raise ValueError("not enough training months for SARIMA")
        fitted = fit_sarima(train)
        backcast_adjusted = np.clip(np.asarray(fitted.forecast(used_holdout), dtype=float), 0, None)
        backcast = np.clip(backcast_adjusted * test_factors, 0, None)
        backtest_model = MODEL_NAME
    except Exception:
        backcast = np.clip(seasonal_naive(train, used_holdout) * test_factors, 0, None)
        backtest_model = NAIVE_NAME

    actual = series.iloc[-used_holdout:].to_numpy(dtype=float)
    errors = actual - backcast
    mae = float(np.mean(np.abs(errors)))
    rmse = float(np.sqrt(np.mean(errors ** 2)))
    nonzero = actual != 0
    mape = float(np.mean(np.abs(errors[nonzero] / actual[nonzero])) * 100) if nonzero.any() else 0.0

    months = [add_months(as_of, index) for index in range(horizon)]
    future_factors = np.asarray([tet_factor(month) for month in months], dtype=float)

    forecast_model = MODEL_NAME
    try:
        if backtest_model == NAIVE_NAME:
            raise ValueError("fallback model")
        fitted_full = fit_sarima(adjusted)
        stats = fitted_full.get_forecast(horizon)
        adjusted_mean = np.clip(np.asarray(stats.predicted_mean, dtype=float), 0, None)
        interval = np.asarray(stats.conf_int(alpha=0.2), dtype=float)
        mean = np.clip(adjusted_mean * future_factors, 0, None)
        lower = np.clip(interval[:, 0] * future_factors, 0, None)
        upper = np.clip(interval[:, 1] * future_factors, 0, None)
    except Exception:
        mean = np.clip(seasonal_naive(adjusted, horizon) * future_factors, 0, None)
        lower = np.clip(mean * 0.8, 0, None)
        upper = mean * 1.2
        forecast_model = NAIVE_NAME

    model_name = forecast_model if forecast_model == backtest_model else f"{backtest_model}->{forecast_model}"
    return ProductForecast(
        product.item_id, product.code, product.name, product.unit,
        round(mae, 4), round(mape, 4), round(rmse, 4), used_holdout,
        months,
        [round(float(value), 4) for value in mean],
        [round(float(value), 4) for value in lower],
        [round(float(value), 4) for value in upper],
        model_name,
    )


def fit_sarima(series: pd.Series):
    model = SARIMAX(
        series,
        order=(0, 1, 1),
        seasonal_order=(0, 1, 1, 12),
        enforce_stationarity=False,
        enforce_invertibility=False,
    )
    return model.fit(disp=False, maxiter=200)


def seasonal_naive(series: pd.Series, horizon: int) -> np.ndarray:
    season = 12
    last_year = series.iloc[-season:].to_numpy(dtype=float)
    values = []
    for index in range(horizon):
        base = last_year[index % len(last_year)]
        growth = 1.0 + 0.005 * (index + 1)
        values.append(max(0.0, base * growth))
    return np.asarray(values, dtype=float)


def write_csv(path: Path, forecasts: list[ProductForecast]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="", encoding="utf-8-sig") as handle:
        writer = csv.writer(handle, delimiter=";")
        writer.writerow([
            "Model", "ProductCode", "ProductName", "ForecastMonth",
            "ForecastQuantity", "LowerBound", "UpperBound", "Mae", "Mape",
        ])
        for forecast in forecasts:
            for index, month in enumerate(forecast.months):
                writer.writerow([
                    forecast.model, forecast.code, forecast.name, month.isoformat(),
                    f"{forecast.quantities[index]:.4f}",
                    f"{forecast.lowers[index]:.4f}",
                    f"{forecast.uppers[index]:.4f}",
                    f"{forecast.mae:.4f}", f"{forecast.mape:.4f}",
                ])


def write_database(connection, forecasts: list[ProductForecast], args: argparse.Namespace,
                   train_from: dt.date, train_to: dt.date) -> int:
    items_without_id = [forecast.code for forecast in forecasts if forecast.item_id is None]
    if items_without_id:
        raise SystemExit(
            "Khong ghi database duoc vi thieu ItemId cho: " + ", ".join(items_without_id)
        )
    for forecast in forecasts:
        values = forecast.quantities + forecast.lowers + forecast.uppers
        if any(not math.isfinite(value) for value in values):
            raise SystemExit(f"Gia tri du bao khong hop le (NaN/Inf) cho {forecast.code}.")
    holdout_used = max(forecast.holdout for forecast in forecasts)
    mae = round(float(np.mean([forecast.mae for forecast in forecasts])), 4)
    mape = round(float(np.mean([forecast.mape for forecast in forecasts])), 4)
    rmse = round(float(np.mean([forecast.rmse for forecast in forecasts])), 4)
    models = {forecast.model for forecast in forecasts}
    model = models.pop() if len(models) == 1 else "Mixed(SARIMA/Naive)"
    note = (
        f"Backtest {holdout_used} tháng; dự báo {args.horizon} tháng; lịch sử {args.history} tháng. "
        f"Hiệu chỉnh Tết: giảm {TET_LOST_WORKING_DAYS} ngày công đúng tháng Tết, "
        f"tháng sau Tết {POST_TET_FACTOR:.2f}. "
        f"MAE/MAPE/RMSE = trung bình cộng trên {len(forecasts)} sản phẩm (không trọng số)."
    )

    cursor = connection.cursor()
    cursor.execute(
        """
        INSERT INTO dbo.ForecastRuns
            (Model, TrainedAt, TrainFrom, TrainTo, HorizonMonths, HoldoutMonths,
             Mae, Mape, Rmse, ProductCount, Note)
        OUTPUT INSERTED.Id
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """,
        model, dt.datetime.now(dt.timezone.utc).replace(tzinfo=None), train_from, train_to,
        args.horizon, holdout_used, mae, mape, rmse, len(forecasts), note,
    )
    run_id = int(cursor.fetchone()[0])

    rows = []
    for forecast in forecasts:
        for index, month in enumerate(forecast.months):
            rows.append((
                run_id, forecast.item_id, month, forecast.quantities[index],
                forecast.lowers[index], forecast.uppers[index], forecast.mae, forecast.mape,
            ))
    cursor.executemany(
        """
        INSERT INTO dbo.ForecastResults
            (ForecastRunId, ItemId, ForecastMonth, ForecastQuantity, LowerBound, UpperBound, Mae, Mape)
        VALUES (?, ?, ?, ?, ?, ?, ?, ?)
        """,
        rows,
    )
    # Giữ 20 lần chạy gần nhất để bảng không phình vô hạn.
    cursor.execute(
        """
        DELETE FROM dbo.ForecastRuns
        WHERE Id NOT IN (SELECT TOP 20 Id FROM dbo.ForecastRuns ORDER BY Id DESC)
        """
    )
    connection.commit()
    return run_id


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    args = parse_args()
    as_of = month_start(dt.date.today())
    if args.as_of:
        as_of = month_start(dt.date.fromisoformat(args.as_of))
    output = args.output or Path("artifacts") / f"forecast-{as_of:%Y%m}.csv"

    connection = None
    if args.input_csv is not None:
        print(f"Doc lich su tu {args.input_csv} ...")
        products = load_from_csv(args.input_csv, as_of, args.history)
        if not args.no_db:
            connection = connect(args.server, args.database, args.driver)
            item_map = {
                str(code): int(item_id)
                for item_id, code in connection.cursor().execute("SELECT Id, Code FROM dbo.Items").fetchall()
            }
            for product in products:
                if product.item_id is None:
                    product.item_id = item_map.get(product.code)
    else:
        print(f"Doc lich su tu {args.database} (den het {add_months(as_of, -1):%m/%Y}) ...")
        connection = connect(args.server, args.database, args.driver)
        products = load_from_database(connection, as_of, args.history)

    forecasts = []
    for product in products:
        result = forecast_product(product, args.horizon, args.holdout, as_of)
        forecasts.append(result)
        print(
            f"  {result.code:<10} {result.model:<24} MAPE {result.mape:6.2f}%  "
            f"MAE {result.mae:>10,.0f}  du bao {result.quantities[0]:,.0f} kg ({result.months[0]:%m/%Y})"
        )

    write_csv(output, forecasts)
    print(f"Da ghi CSV: {output} ({len(forecasts) * args.horizon} dong)")

    if connection is not None and not args.no_db:
        # Mọi chuỗi đều kết thúc ở tháng liền trước as_of; chuỗi bắt đầu sớm nhất quyết định TrainFrom.
        first = min(product.series.index.min() for product in products).date()
        last = max(product.series.index.max() for product in products).date()
        train_to = add_months(last, 1) - dt.timedelta(days=1)
        try:
            run_id = write_database(connection, forecasts, args, first, train_to)
        except Exception as error:  # bảng chưa migrate hoặc lỗi kết nối
            connection.rollback()
            raise SystemExit(
                "Khong ghi duoc database. Hay chay ung dung mot lan de migrate "
                f"ForecastRuns/ForecastResults, sau do thu lai. Chi tiet: {error}"
            ) from error
        print(f"Da ghi database: ForecastRun #{run_id}, {len(forecasts)} san pham x {args.horizon} thang.")
        connection.close()
    elif args.no_db:
        print("Bo qua ghi database (--no-db).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
