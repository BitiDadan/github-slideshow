using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FinanceMappingTool;
using Microsoft.SqlServer.TransactSql.ScriptDom;
static class CompanyExportChecks
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Invalid(Action action,string name){bool bad=false;try{action();}catch(InvalidDataException){bad=true;}Check(bad,name);}
    static void Parse(string sql){IList<ParseError> errors;new TSql120Parser(true).Parse(new StringReader(sql),out errors);Check(errors.Count==0,"company SQL parses with SQL2014: "+string.Join(";",errors.Select(e=>e.Message)));}
    public static void Run()
    {
        string rule=Path.GetTempFileName();File.WriteAllText(rule,"<MappingRules />");
        try
        {
            var seed=new List<MappingRow>{new MappingRow{ExcelRow=2,FeeNo="0001",FeeName="国内名称",FeeNoOverseas="F001",FeeNameOverseas="Foreign",OverseasType="KDVoucher",Memo="",CustomerType="1",CreditDebitType=""}};
            string parsedCode, parsedName;
            Check(CompanyExportOptions.TryParseCompanyText("[090102]DEMO ANZ PTY LTD",out parsedCode,out parsedName) && parsedCode=="090102" && parsedName=="DEMO ANZ PTY LTD","bracketed company input preserves leading zero and complete long name");
            var parsedCompany=new CompanyExportOptions("KDVoucher",parsedCode,parsedName,"AUD");parsedCompany.Validate();
            Check(parsedCompany.CompanyCode=="090102" && parsedCompany.Memo=="[090102]DEMO ANZ PTY LTD" && parsedCompany.AccountTypes[0]=="90102@01","parsed company code stays textual while account option independently removes zeros");
            Check(CompanyExportOptions.TryParseCompanyText("  DEMO [000123] ANZ 2026  ",out parsedCode,out parsedName) && parsedCode=="000123" && parsedName=="DEMO  ANZ 2026","company name retains text and digits outside bracketed code");
            Check(CompanyExportOptions.TryParseCompanyText("[000000]中文公司 123",out parsedCode,out parsedName) && parsedCode=="000000" && parsedName=="中文公司 123","all-zero code and Unicode company name are preserved as text");
            Check(new[]{"090102","[ABC]Demo","[090102Demo","[01][02]Demo","[０９０１０２]Demo",""}.All(value=>!CompanyExportOptions.TryParseCompanyText(value,out parsedCode,out parsedName)),"plain or malformed input is not automatically split");
            var company=new CompanyExportOptions(" KDVoucher "," 000123 ","演示公司 O'Brien"," VND ");company.Validate();
            Check(company.OverseasType=="KDVoucherVND" && company.AccountTypes.SequenceEqual(new[]{"123@01","123@02"}) && company.Memo=="[000123]演示公司 O'Brien","company code leading zero, suffix and memo composition");
            var rows=MappingEngine.ForType(seed,"KDVoucher",rule,company.Currency);
            Check(rows[0].OverseasType==company.OverseasType && seed[0].OverseasType=="KDVoucher","subject effective mapping type follows base plus currency without mutating source");
            string sql=MappingEngine.Sql(rows,"DemoDB",company);Parse(sql);
            Check(sql.Contains("([CompanyCode],[AccountType],[OverseasType],[LanguageType],[Memo],[IsRoundOff],[SendVoucherType])"),"company INSERT explicitly includes nullable SendVoucherType with default zero");
            Check(!sql.Contains("[SendVoucherType] IS NULL") && !sql.Contains("[SendVoucherType]<>"),"existing nullable or configured SendVoucherType does not cause a new company conflict");
            var sendCompany=new CompanyExportOptions("KDVoucher","60080305","Demo","VND");
            string sendSql=MappingEngine.Sql(MappingEngine.ForType(seed,"KDVoucher",rule,"VND"),"DemoDB",sendCompany);Parse(sendSql);
            int sendUpdate=sendSql.IndexOf("UPDATE [dbo].[VoucherCompanyRelation] SET [SendVoucherType]=1",StringComparison.Ordinal);
            Check(sendUpdate>sendSql.LastIndexOf("INSERT INTO",StringComparison.Ordinal) && sendUpdate<sendSql.IndexOf("COMMIT TRANSACTION",StringComparison.Ordinal),"special company UPDATE runs after every INSERT and before transaction commit");
            Check(sendSql.Contains("WHERE [CompanyCode]='60080305' AND [AccountType] LIKE '%@01%' AND [IsDeleted]=0 AND ([SendVoucherType] IS NULL OR [SendVoucherType]<>1);"),"post-insert update targets only matching company @01 records that are active and not already one");
            Check(sendSql.Split(new[]{"UPDATE [dbo].[VoucherCompanyRelation]"},StringSplitOptions.None).Length==2 && !sendSql.Contains("SET [SendVoucherType]=0"),"only one main-ledger update is emitted; subsidiary is not updated");
            Check(sendSql.Contains("VALUES ('60080305','60080305@01','KDVoucherVND','VND',N'[60080305]Demo',0,0);") && sendSql.Contains("VALUES ('60080305','60080305@02','KDVoucherVND02','CNY',N'[60080305]Demo',0,0);"),"special company still INSERTs zero for both ledgers before independent update");
            Check(sendSql.IndexOf("SET @inserted = @@ROWCOUNT;",StringComparison.Ordinal)<sendUpdate && sendSql.IndexOf("SET @sendVoucherTypeUpdated = @@ROWCOUNT;",StringComparison.Ordinal)>sendUpdate && sendSql.Contains("@sendVoucherTypeUpdated AS [发送凭证类型更新条数]"),"subject insert counts preserved and special update count reported separately");
            foreach(string otherCode in new[]{"60080306","060080305",""})
            {
                string otherSql=MappingEngine.Sql(MappingEngine.ForType(seed,"KDVoucher",rule,"VND"),"DemoDB",new CompanyExportOptions("KDVoucher",otherCode,"Demo","VND"));Parse(otherSql);
                Check(!otherSql.Contains("UPDATE [dbo].[VoucherCompanyRelation]") && !otherSql.Contains("@sendVoucherTypeUpdated"),"send-type exception uses exact UI company code only: "+otherCode);
            }
            Check(sql.Contains("IF NOT EXISTS (SELECT 1 FROM [dbo].[BaseCurrencyDefine] WHERE [CompanyCode]='000123')") &&
                sql.Contains("SELECT '000123' AS [CompanyCode],'VND' AS [BaseCurrencyNo],GETDATE() AS [CreateDate],'' AS [NCCAccountType];"),"company base currency uses original UI company code and currency with existence guard");
            Check(sql.Split(new[]{"INSERT INTO [dbo].[BaseCurrencyDefine]"},StringSplitOptions.None).Length==2,"company base currency generated once for both ledgers");
            int baseCurrency=sql.IndexOf("    -- 公司本币",StringComparison.Ordinal);
            Check(sql.IndexOf("BEGIN TRANSACTION",StringComparison.Ordinal)<sql.IndexOf("    -- 凭证公司",StringComparison.Ordinal) &&
                sql.IndexOf("    -- 凭证公司",StringComparison.Ordinal)<baseCurrency && baseCurrency<sql.IndexOf("    -- 凭证类型",StringComparison.Ordinal) &&
                baseCurrency<sql.IndexOf("COMMIT TRANSACTION",StringComparison.Ordinal),"base currency appears between company and voucher type blocks within transaction");
            Check(company.GetCompanyOverseasType("123@01")=="KDVoucherVND" && company.GetCompanyOverseasType("123@02")=="KDVoucherVND02","company OverseasType uses currency and adds 02 only for second account");
            foreach(string account in new[]{"123@01","123@02"})
                Check(sql.Contains("VALUES ('000123','"+account+"','"+company.GetCompanyOverseasType(account)+"','"+(account.EndsWith("@02")?"CNY":"VND")+"',N'[000123]演示公司 O''Brien',0,0);"),"company tuple uses per-ledger mapping type and currency: "+account);
            Check(sql.Contains("CONVERT(varbinary(max),CASE [AccountType] WHEN '123@01' THEN 'VND' WHEN '123@02' THEN 'CNY' END)"),"existing company currency conflict checks expect UI currency for main and CNY for secondary");
            Check(sql.Contains("WHEN '123@01' THEN 'KDVoucherVND'") && sql.Contains("WHEN '123@02' THEN 'KDVoucherVND02'"),"existing company checks use per-account expected OverseasType");
            Check(rows[0].OverseasType=="KDVoucherVND" && sql.Contains("VALUES ('A','A','KDVoucherVND','');") && sql.Contains("VALUES ('A','A','KDVoucherVND02','');"),"subject and voucher types use currency-based main and secondary ledgers");
            Check(sql.Split(new[]{"INSERT INTO [dbo].[VoucherCompanyRelation]"},StringSplitOptions.None).Length==3,"exactly two company INSERT statements");
            Check(sql.Contains("GROUP BY [AccountType] HAVING COUNT_BIG(*)>1") &&
                sql.Contains("IF NOT EXISTS (SELECT 1 FROM @CompanyExisting WHERE [AccountType]='123@01')") &&
                sql.Contains("IF NOT EXISTS (SELECT 1 FROM @CompanyExisting WHERE [AccountType]='123@02')"),"duplicate/existence checks distinguish the two accounts");
            Check(sql.Split(new[]{"SET @companyInserted += 1;"},StringSplitOptions.None).Length==3 && !sql.Contains("SET @companyInserted = 1;"),"company insert count accumulates both new accounts");
            Check(sql.Contains("[CompanyCode]='000123' AND [AccountType] IN ('123@01','123@02') AND [IsDeleted]=0") && sql.Contains("THROW 50006") && sql.Contains("THROW 50007"),"repeat company deployment checks active key, duplicates and conflicting contents");
            int transaction=sql.IndexOf("BEGIN TRANSACTION",StringComparison.Ordinal), companyInsert=sql.IndexOf("INSERT INTO [dbo].[VoucherCompanyRelation]",StringComparison.Ordinal);
            Check(transaction<companyInsert && companyInsert<sql.IndexOf("COMMIT TRANSACTION",StringComparison.Ordinal) && sql.Contains("ROLLBACK TRANSACTION"),"company and subject imports share transaction rollback");
            Check(sql.Contains("@companyInserted AS [公司关系新增条数]"),"company insert count included");
            var two=MappingEngine.ForType(seed,"KDVoucher02",rule,"CNY");
            Check(two[0].FeeNoOverseas=="0001" && two[0].OverseasType=="KDVoucher02CNY" && two[0].Memo=="02账套","explicit legacy 02 conversion follows base type before currency is appended");
            Parse(MappingEngine.Sql(two,"DemoDB",new CompanyExportOptions("KDVoucher02","000123","Demo","CNY")));
            var noCompany=new CompanyExportOptions("KDVoucher","","","VND");
            string legacy=MappingEngine.Sql(MappingEngine.ForType(seed,"KDVoucher",rule,"VND"),"DemoDB",noCompany);Parse(legacy);
            Check(noCompany.OverseasType=="KDVoucherVND" && !legacy.Contains("VoucherCompanyRelation"),"empty company code skips company relation and retains subject export");
            Check(!legacy.Contains("BaseCurrencyDefine") && legacy.Contains("公司编码为空，跳过公司本币"),"empty UI company code skips base currency insert");
            Invalid(()=>MappingEngine.Sql(seed,"DemoDB",company),"subject type inconsistent with its base and currency blocks export");
            Invalid(()=>new CompanyExportOptions("Demo","123456789012345678","Demo","VND").Validate(),"AccountType length includes @01/@02 suffix");
            Invalid(()=>CompanyExportOptions.ComposeMappingType(new string('A',45),"123456"),"combined mapping type length enforced");
            Invalid(()=>new CompanyExportOptions("Demo","001",new string('名',400),"VND").Validate(),"company Memo field length includes prefix");
            Invalid(()=>new CompanyExportOptions("Demo","001","Demo","").Validate(),"company currency required");
            Invalid(()=>CompanyExportOptions.ComposeMappingType("Demo","中文"),"currency rejects unsupported characters");
            var aud=new CompanyExportOptions("KDVoucher","000123","Demo","AUD");aud.Validate();
            Check(aud.OverseasType=="KDVoucherAUD" && aud.SecondaryOverseasType=="KDVoucherAUD02", "UI mapping types use currency and fixed secondary suffix");
            Check(new CompanyExportOptions("KDVoucher","999","Demo","AUD").OverseasType==aud.OverseasType,"changing company code does not change mapping type");
            Invalid(()=>new CompanyExportOptions("Demo","","","").Validate(),"currency required even with no company code");
            Check(aud.GetCompanyOverseasType("123@01")=="KDVoucherAUD" && aud.GetCompanyOverseasType("123@02")=="KDVoucherAUD02","AUD company mappings match requested rule");
            foreach(string unit in new[]{"AUD","VND","CNY"})
            {
                var perCurrency=new CompanyExportOptions("KDVoucher","000123","Demo",unit);
                string ledgerSql=MappingEngine.Sql(MappingEngine.ForType(seed,"KDVoucher",rule,unit),"DemoDB",perCurrency);Parse(ledgerSql);
                Check(ledgerSql.Contains("SELECT '000123' AS [CompanyCode],'"+unit+"' AS [BaseCurrencyNo],GETDATE() AS [CreateDate],'' AS [NCCAccountType];"),"base currency follows UI rather than subsidiary currency for "+unit);
                Check(perCurrency.GetCompanyCurrency("123@01")==unit && perCurrency.GetCompanyCurrency("123@02")=="CNY","secondary currency stays CNY for UI currency "+unit);
                Check(ledgerSql.Contains("VALUES ('000123','123@01','KDVoucher"+unit+"','"+unit+"',N'[000123]Demo',0,0);") &&
                    ledgerSql.Contains("VALUES ('000123','123@02','KDVoucher"+unit+"02','CNY',N'[000123]Demo',0,0);"),"company inserts preserve mapping naming and set ledger currency for "+unit);
            }
            Invalid(()=>aud.GetCompanyOverseasType("123@03"),"unexpected company account rejected");
            Invalid(()=>aud.GetCompanyCurrency("123@03"),"unexpected company currency account rejected");
            new CompanyExportOptions(new string('A',45),"1","Demo","VND").Validate();
            Invalid(()=>new CompanyExportOptions(new string('A',46),"1","Demo","VND").Validate(),"company type length includes currency and second-account 02 suffix");
            var quote=new CompanyExportOptions("Demo","A'1","中文'名称","VND");
            string escaped=MappingEngine.Sql(MappingEngine.ForType(seed,"Demo",rule,"VND"),"DemoDB",quote);Parse(escaped);
            Check(escaped.Contains("'A''1@01'") && escaped.Contains("'A''1@02'") && escaped.Contains("N'[A''1]中文''名称'"),"all company inputs SQL-escaped");
            Check(escaped.Contains("[BaseCurrencyDefine] WHERE [CompanyCode]='A''1'") && escaped.Contains("SELECT 'A''1' AS [CompanyCode],'VND' AS [BaseCurrencyNo]"),"base currency SQL escapes original company code");
            foreach(string code in new[]{"090102","90102","000000","0"})
            {
                string expected=(code=="000000" || code=="0")?"0":"90102";
                var normalized=new CompanyExportOptions("KDVoucher",code,"Demo","AUD");normalized.Validate();
                Check(normalized.AccountTypes.SequenceEqual(new[]{expected+"@01",expected+"@02"}) && normalized.CompanyCode==code && normalized.Memo=="["+code+"]Demo","normalize only account prefix without changing original company fields: "+code);
                string normalizedSql=MappingEngine.Sql(MappingEngine.ForType(seed,"KDVoucher",rule,"AUD"),"DemoDB",normalized);Parse(normalizedSql);
                Check(normalizedSql.Contains("VALUES ('"+code+"','"+expected+"@01','KDVoucherAUD','AUD',N'["+code+"]Demo',0,0);") &&
                    normalizedSql.Contains("VALUES ('"+code+"','"+expected+"@02','KDVoucherAUD02','CNY',N'["+code+"]Demo',0,0);"),"normalized main and secondary INSERT values: "+code);
                Check(normalizedSql.Contains("[CompanyCode]='"+code+"' AND [AccountType] IN ('"+expected+"@01','"+expected+"@02')") &&
                    normalizedSql.Contains("WHEN '"+expected+"@02' THEN 'CNY'"),"normalized account lookup and expected currency: "+code);
            }
            Invalid(()=>new CompanyExportOptions("Demo","090102","Demo","AUD").GetCompanyCurrency("090102@02"),"unnormalized account rejected by currency lookup");
            foreach(bool removeZeros in new[]{true,false})
            foreach(string code in new[]{"090102","90102","000000"})
            {
                string expected=removeZeros?(code=="000000"?"0":"90102"):code;
                var optional=new CompanyExportOptions("KDVoucher",code,"Demo","AUD",removeZeros);optional.Validate();
                Check(optional.RemoveAccountLeadingZeros==removeZeros && optional.AccountTypes.SequenceEqual(new[]{expected+"@01",expected+"@02"}),"optional leading zeros rule "+removeZeros+" for "+code);
                string optionalSql=MappingEngine.Sql(MappingEngine.ForType(seed,"KDVoucher",rule,"AUD"),"DemoDB",optional);Parse(optionalSql);
                Check(optionalSql.Contains("VALUES ('"+code+"','"+expected+"@01','KDVoucherAUD','AUD',N'["+code+"]Demo',0,0);") &&
                    optionalSql.Contains("VALUES ('"+code+"','"+expected+"@02','KDVoucherAUD02','CNY',N'["+code+"]Demo',0,0);"),"both ledger INSERTs follow checkbox without changing company fields "+removeZeros+" for "+code);
                Check(optionalSql.Contains("[AccountType] IN ('"+expected+"@01','"+expected+"@02')") &&
                    optionalSql.Contains("WHEN '"+expected+"@02' THEN 'CNY'"),"existing company lookup and currency checks follow checkbox "+removeZeros+" for "+code);
            }
            Check(new CompanyExportOptions("Demo","090102","Demo","AUD").RemoveAccountLeadingZeros,"leading zero rule defaults to checked");
        }
        finally{File.Delete(rule);}
    }
}
