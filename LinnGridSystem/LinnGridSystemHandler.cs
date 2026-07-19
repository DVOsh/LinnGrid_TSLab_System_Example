using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using TSLab.Script;
using TSLab.Script.Control;
using TSLab.Script.Handlers;
using TSLab.Script.Helpers;
using TSLab.Script.Optimization;

namespace LinnGridSystem
{
    public class LinnGridSystemHandler : IExternalScript
    {
        public InitialDeposit Deposit = new InitialDeposit();

        public MACDEx MACDEx = new MACDEx();

        public PositionChangeEntryPrice PosChangeEntryPrice = new PositionChangeEntryPrice();
        public PositionChangeExitPrice PosChangeExitPrice = new PositionChangeExitPrice();
        public PositionChangeEntryBarNumber PosChangeEntryBarNum = new PositionChangeEntryBarNumber();
        public PositionChangeExitBarNumber PosChangeExitBarNum = new PositionChangeExitBarNumber();

        public WholeTimeProfit AllTimeProfitUnfix = new WholeTimeProfit();
        public WholeTimeProfit AllTimeProfitMaxFix = new WholeTimeProfit();

        public OptimProperty StartLot = new OptimProperty(200, 1, 1000, 1);
        public OptimProperty MaxLotsLevelPct = new OptimProperty(200, 100, 1000, 5);

        public IntOptimProperty MACDPeriod1 = new IntOptimProperty(120, 20, 200, 2);
        public IntOptimProperty MACDPeriod2 = new IntOptimProperty(260, 100, 300, 2);
        public IntOptimProperty EMAFastPeriod = new IntOptimProperty(180, 100, 250, 1);
        public IntOptimProperty EMASlowPeriod = new IntOptimProperty(13, 1, 50, 1);

        public OptimProperty PriceStepForChange = new OptimProperty(5.0, 0.1, 10.0, 0.1);
        public OptimProperty LotsPartForChange = new OptimProperty(20.0, 5.0, 100.0, 5.0);

        public OptimProperty RiskPctParam = new OptimProperty(50.0, 1.0, 100.0, 1.0);

        public void Execute(IContext ctx, ISecurity sec)
        {
            //Первоначальная настройка количества баров
            int startBar = ctx.TradeFromBar;
            startBar = Math.Max(startBar, Math.Max(MACDPeriod1.Value, MACDPeriod2.Value));
            int barsCount = sec.Bars.Count;
            if (ctx.IsLastBarUsed)
                barsCount--;
            
            //Объявление переменных
            IPosition longPos, shortPos;
            bool bStartLong, bStartShort;
            double longIncreasePrice, longDecreasePrice;
            double shortIncreasePrice, shortDecreasePrice;
            double longIncreaseShares, shortIncreaseShares;
            double maxPrice, maxQtyLong, maxQtyShort;
            double monNeedLong, monNeedShort;
            int[] openPosList = new int[barsCount];
            double[] profitUnfixList = new double[barsCount];
            double[] profitFixList = new double[barsCount];
            double[] profitMaxFixList = new double[barsCount];
            double[] drawdownLevelList = new double[barsCount];
            bool[] isStopOpenPos = new bool[barsCount];


            //Расчет индикаторов, инициализация списков
            IList<double> closePrices = sec.ClosePrices;

            MACDEx.Context = ctx;
            MACDEx.Period1 = MACDPeriod1;
            MACDEx.Period2 = MACDPeriod2;
            IList<double> macdList = ctx.GetData($"MACD({MACDPeriod1}, {MACDPeriod2})",
                new[] { MACDPeriod1.ToString(), MACDPeriod2.ToString() },
                () => MACDEx.Execute(closePrices));

            IList<double> emaFastList = ctx.GetData($"EMAFast({EMAFastPeriod})",
                new[] { MACDPeriod1.ToString(), MACDPeriod2.ToString(), EMAFastPeriod.ToString() },
                () => Series.EMA(macdList, EMAFastPeriod));
            IList<double> emaSlowList = ctx.GetData($"EMASlow({EMASlowPeriod})",
                new[] { MACDPeriod1.ToString(), MACDPeriod2.ToString(), EMAFastPeriod.ToString(), EMASlowPeriod.ToString() },
                () => Series.EMA(emaFastList, EMASlowPeriod));

            //Инициализация переменных для работы с портфелем
            AllTimeProfitUnfix.ProfitKind = ProfitKind.Unfixed;
            AllTimeProfitMaxFix.ProfitKind = ProfitKind.MaxFixed;

            //Присваивание начальных значений переменным
            longIncreasePrice = longDecreasePrice = 0;
            shortIncreasePrice = shortDecreasePrice = 0;
            maxPrice = maxQtyLong = maxQtyShort = 0;


            for (int i = startBar; i < barsCount; i++)
            {
                //Получение объектов позиций
                longPos = sec.Positions.GetLastActiveForSignal("LE");
                shortPos = sec.Positions.GetLastActiveForSignal("SE");

                //Расчет флагов на вход в позиции
                bStartLong = longPos == null &&
                    (emaFastList[i - 1] <= emaSlowList[i - 1] && emaFastList[i] > emaSlowList[i]);
                bStartShort = shortPos == null &&
                    (emaFastList[i - 1] >= emaSlowList[i - 1] && emaFastList[i - 1] < emaSlowList[i]);

                //Входы в позиции
                if (bStartLong)
                {
                    sec.Positions.BuyAtMarket(i + 1, StartLot, "LE");
                    openPosList[i] = 1;
                }
                if (bStartShort)
                {
                    sec.Positions.SellAtMarket(i + 1, StartLot, "SE");
                    openPosList[i] = -1;
                }
                
                //Работа с позициями
                if (longPos != null)
                {
                    longIncreaseShares = 
                        Math.Round(longPos.Shares + (longPos.SharesOrigin * LotsPartForChange / 100.0)) > longPos.SharesOrigin * MaxLotsLevelPct / 100.0 ?
                        longPos.Shares : Math.Round(longPos.Shares + (longPos.SharesOrigin * LotsPartForChange / 100.0));
                    
                    if (longPos.EntryBarNum == i)
                    {
                        longIncreasePrice = Math.Round(longPos.EntryPrice * (1.0 - PriceStepForChange / 100.0), 1);
                        longDecreasePrice = Math.Round(longPos.EntryPrice * (1.0 + PriceStepForChange / 100.0), 1);
                    }

                    if (PosChangeEntryBarNum.Execute(longPos, i) == i)
                    {
                        longIncreasePrice = Math.Round(PosChangeEntryPrice.Execute(longPos, i) * (1.0 - PriceStepForChange / 100.0), 1);
                        longDecreasePrice = Math.Round(PosChangeEntryPrice.Execute(longPos, i) * (1.0 + PriceStepForChange / 100.0), 1);
                    }
                    if (PosChangeExitBarNum.Execute(longPos, i) == i)
                    {
                        longIncreasePrice = Math.Round(PosChangeExitPrice.Execute(longPos, i) * (1.0 - PriceStepForChange / 100.0), 1);
                        longDecreasePrice = Math.Round(PosChangeExitPrice.Execute(longPos, i) * (1.0 + PriceStepForChange / 100.0), 1);
                    }

                    longPos.ChangeAtPrice(i + 1, longIncreasePrice, longIncreaseShares, "LC+");
                    longPos.ChangeAtPrice(i + 1, longDecreasePrice, Math.Round(longPos.Shares - (longPos.SharesOrigin * LotsPartForChange / 100.0)), "LC-");

                    if(longPos.Shares > maxQtyLong)
                        maxQtyLong = longPos.Shares;
                }
                if (shortPos != null)
                {
                    shortIncreaseShares = 
                        Math.Round(-shortPos.Shares + (shortPos.SharesOrigin * LotsPartForChange / 100.0)) < shortPos.SharesOrigin * MaxLotsLevelPct / 100.0 ?
                        -shortPos.Shares : Math.Round(-shortPos.Shares + (shortPos.SharesOrigin * LotsPartForChange / 100.0));

                    if (shortPos.EntryBarNum == i)
                    {
                        shortIncreasePrice = Math.Round(shortPos.EntryPrice * (1.0 + PriceStepForChange / 100.0), 1);
                        shortDecreasePrice = Math.Round(shortPos.EntryPrice * (1.0 - PriceStepForChange / 100.0), 1);
                    }

                    if (PosChangeExitBarNum.Execute(shortPos, i) == i)
                    {
                        shortIncreasePrice = Math.Round(PosChangeExitPrice.Execute(shortPos, i) * (1.0 + PriceStepForChange / 100.0), 1);
                        shortDecreasePrice = Math.Round(PosChangeExitPrice.Execute(shortPos, i) * (1.0 - PriceStepForChange / 100.0), 1);
                    }
                    if (PosChangeEntryBarNum.Execute(shortPos, i) == i)
                    {
                        shortIncreasePrice = Math.Round(PosChangeEntryPrice.Execute(shortPos, i) * (1.0 + PriceStepForChange / 100.0), 1);
                        shortDecreasePrice = Math.Round(PosChangeEntryPrice.Execute(shortPos, i) * (1.0 - PriceStepForChange / 100.0), 1);
                    }

                    shortPos.ChangeAtPrice(i + 1, shortIncreasePrice, shortIncreaseShares, "SC+");
                    shortPos.ChangeAtPrice(i + 1, shortDecreasePrice, Math.Round(-shortPos.Shares - (shortPos.SharesOrigin * LotsPartForChange / 100.0)), "SC-");

                    if(shortPos.Shares > maxQtyShort)
                        maxQtyShort = shortPos.Shares;
                }

                //Получение данных для формирования дополнительных графиков (прибыли и просадки)

                profitUnfixList[i] = AllTimeProfitUnfix.Execute(sec, i);
                profitMaxFixList[i] = AllTimeProfitMaxFix.Execute(sec, i);
                drawdownLevelList[i] = profitMaxFixList[i] - Deposit.Execute(sec, i) * RiskPctParam / 100.0;

                if (profitUnfixList[i] < drawdownLevelList[i])
                    isStopOpenPos[i] = true;

                if (closePrices[i] > maxPrice)
                    maxPrice = closePrices[i];
            }

            //Расчет необходимого количества денег
            monNeedLong = maxPrice * maxQtyLong;
            monNeedShort = maxPrice * maxQtyShort;

            if (ctx.IsOptimization)
                return;

            //Отрисовка графиков
            IPane macdPane = ctx.CreatePane("MACDPane", 20, false, false);

            //Индикаторы
            macdPane.AddList($"MACD({MACDPeriod1}, {MACDPeriod2})", macdList, ListStyles.HISTOHRAM_FILL, ScriptColors.DarkGoldenrod, 
                LineStyles.SOLID, PaneSides.RIGHT).AlternativeColor = ScriptColors.Bisque;
            macdPane.AddList($"Fast EMA({EMAFastPeriod})", emaFastList, ListStyles.LINE, ScriptColors.Gray, 
                LineStyles.DOT, PaneSides.RIGHT);
            macdPane.AddList($"Slow EMA({EMASlowPeriod})", emaSlowList, ListStyles.LINE, ScriptColors.FloralWhite,
                LineStyles.DOT, PaneSides.RIGHT);

            macdPane.AddList("Signals", openPosList, ListStyles.HISTOHRAM_LINE, ScriptColors.Aquamarine, 
                LineStyles.SOLID, PaneSides.LEFT).AlternativeColor = ScriptColors.Magenta;

            //Статистика
            IPane profitPane = ctx.CreatePane($"Profit pane({Math.Round(RiskPctParam.Value)}%)", 20, false, false);
            profitPane.AddList("Unfixed profit", profitUnfixList, ListStyles.HISTOHRAM_FILL, ScriptColors.Green, 
                LineStyles.SOLID, PaneSides.RIGHT).AlternativeColor = ScriptColors.Red;
            profitPane.AddList("Max fixed profit", profitMaxFixList, ListStyles.LINE, ScriptColors.LightGray,
                LineStyles.DASH, PaneSides.RIGHT);
            profitPane.AddList("Drawdown level", drawdownLevelList, ListStyles.LINE, ScriptColors.Gray,
                LineStyles.DOT, PaneSides.RIGHT);
            profitPane.AddList("Stop open positions", isStopOpenPos, ListStyles.HISTOHRAM_LINE, ScriptColors.Red,
                LineStyles.SOLID, PaneSides.LEFT);

            //Создание контрольной панели
            IControlPane gridControlPane = ctx.CreateControlPane("LinnGridControlPane", "LinnGridControlPane", "Grid settings");

            //Параметры индикаторов
            gridControlPane.AddControl("MACDset", "MACD fast", ControlParameterType.NumericUpDown, true, 20.0, 20.0, 100.0, 
                double.NaN, false, false, "", MACDPeriod1).IsNeedRecalculate = true;
            gridControlPane.AddControl("MACDset", "MACD slow", ControlParameterType.NumericUpDown, true, 20.0, 80.0, 100.0,
                double.NaN, false, false, "", MACDPeriod2).IsNeedRecalculate = true;
            gridControlPane.AddControl("EMAfastSet", "Fast EMA", ControlParameterType.NumericUpDown, true, 135.0, 20.0, 140.0,
                double.NaN, false, false, "", EMAFastPeriod).IsNeedRecalculate = true;
            gridControlPane.AddControl("EMAslowSet", "Slow EMA", ControlParameterType.NumericUpDown, true, 135.0, 80.0, 140.0,
                double.NaN, false, false, "", EMASlowPeriod).IsNeedRecalculate = true;
            gridControlPane.AddSeparatorElement("sep1", true, 5.0, 140.0, 285.0, double.NaN, ScriptColors.LightGray, false);

            //Параметры позиции
            gridControlPane.AddControl("LotsSet", "Lots start", ControlParameterType.NumericUpDown, true, 20.0, 150.0, 100.0,
                double.NaN, false, false, "", StartLot).IsNeedRecalculate = true;
            gridControlPane.AddControl("MaxLotsLvlPctSet", "Max lots level (%)", ControlParameterType.NumericUpDown, true, 20.0, 210.0, 100.0,
                double.NaN, false, false, "", MaxLotsLevelPct).IsNeedRecalculate = true;
            gridControlPane.AddControl("PriceStepSet", "Price step for change (%)", ControlParameterType.NumericUpDown, true, 135.0, 150.0, 140.0,
                double.NaN, false, false, "", PriceStepForChange).IsNeedRecalculate = true;
            gridControlPane.AddControl("LotsPartSet", "Lots part for change (%)", ControlParameterType.NumericUpDown, true, 135.0, 210.0, 140.0,
                double.NaN, false, false, "", LotsPartForChange).IsNeedRecalculate = true;
            gridControlPane.AddSeparatorElement("sep2", true, 5.0, 270.0, 285.0, double.NaN, ScriptColors.LightGray, false);

            //Информация для портфеля
            gridControlPane.AddControl("NeedForLongValue", "Money needed for long", ControlParameterType.NumericValue, true, 20.0, 280.0, double.NaN,
                double.NaN, true, false, "", monNeedLong, "MoneyNeedForLongId", "AutoProperty", "АвтоЗначение", 2);
            gridControlPane.AddControl("NeedForShortValue", "Money needed for short", ControlParameterType.NumericValue, true, 20.0, 340.0, double.NaN,
                double.NaN, true, false, "", monNeedShort, "MoneyNeedForShortId", "AutoProperty", "АвтоЗначение", 2);
            gridControlPane.AddSeparatorElement("sep3", true, 5.0, 390.0, 285.0, double.NaN, ScriptColors.LightGray, false);

            //Параметры риска
            gridControlPane.AddControl("RiskForMarginSet", "Drawdown (%)", ControlParameterType.NumericUpDown, true, 20.0, 400.0, double.NaN,
                double.NaN, false, false, "", RiskPctParam).IsNeedRecalculate = true;
        }
    }
}
