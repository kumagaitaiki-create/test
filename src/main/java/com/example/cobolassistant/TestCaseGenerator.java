package com.example.cobolassistant;

import java.util.List;

/**
 * Generates test viewpoints from COBOL parse result.
 *
 * Required viewpoints:
 * - Normal
 * - Abnormal
 * - Boundary
 * - File abnormal
 */
public class TestCaseGenerator {

    public String generateViewpoints(CobolParser.ParseResult result) {
        StringBuilder sb = new StringBuilder();

        List<String> selectFiles = result.selectFiles();
        List<String> fdFiles = result.fdFiles();
        List<String> callTargets = result.callTargets();

        sb.append("[正常系]").append(System.lineSeparator());
        sb.append("- 想定データで最終結果が正しく出力されること").append(System.lineSeparator());
        if (!callTargets.isEmpty()) {
            sb.append("- CALL先( ").append(String.join(", ", callTargets)).append(" )が正常応答すること").append(System.lineSeparator());
        }

        sb.append(System.lineSeparator());
        sb.append("[異常系]").append(System.lineSeparator());
        sb.append("- 不正形式データ入力時にエラー処理へ遷移すること").append(System.lineSeparator());
        sb.append("- CALL先でエラーコードが返る場合に異常終了/リカバリできること").append(System.lineSeparator());

        sb.append(System.lineSeparator());
        sb.append("[境界値]").append(System.lineSeparator());
        sb.append("- 数値項目の最小値/最大値/桁あふれ付近を検証すること").append(System.lineSeparator());
        sb.append("- 文字項目の空文字/最大桁/超過桁を検証すること").append(System.lineSeparator());

        sb.append(System.lineSeparator());
        sb.append("[ファイル異常]").append(System.lineSeparator());
        if (!selectFiles.isEmpty() || !fdFiles.isEmpty()) {
            sb.append("- 対象ファイル: SELECT(")
                    .append(selectFiles.isEmpty() ? "なし" : String.join(", ", selectFiles))
                    .append(") FD(")
                    .append(fdFiles.isEmpty() ? "なし" : String.join(", ", fdFiles))
                    .append(")")
                    .append(System.lineSeparator());
        }
        sb.append("- ファイル未存在、権限不足、読み取り失敗時のハンドリングを確認すること").append(System.lineSeparator());
        sb.append("- レコード破損時のスキップ/異常終了動作を確認すること").append(System.lineSeparator());

        return sb.toString();
    }
}
