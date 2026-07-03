package com.example.cobolassistant;

import java.util.Map;

/**
 * Generates a readable process summary from parse result.
 */
public class SummaryGenerator {

    public String generateSummary(CobolParser.ParseResult result, String question) {
        Map<String, Integer> ops = result.operationCounts();

        StringBuilder sb = new StringBuilder();
        sb.append("このプログラムは、");

        if (ops.getOrDefault("OPEN", 0) > 0 || ops.getOrDefault("CLOSE", 0) > 0) {
            sb.append("ファイルのオープン/クローズを行い、");
        }

        if (ops.getOrDefault("READ", 0) > 0) {
            sb.append("入力データを読み取り、");
        }

        if (ops.getOrDefault("WRITE", 0) > 0) {
            sb.append("結果を出力し、");
        }

        if (ops.getOrDefault("CALL", 0) > 0) {
            sb.append("外部サブプログラムを呼び出し、");
        }

        if (ops.getOrDefault("PERFORM", 0) > 0) {
            sb.append("手続きブロックを繰り返し実行する構成です。");
        } else {
            sb.append("主要処理を順次実行する構成です。");
        }

        sb.append(System.lineSeparator());
        sb.append("操作回数: ")
                .append("READ=").append(ops.getOrDefault("READ", 0)).append(", ")
                .append("WRITE=").append(ops.getOrDefault("WRITE", 0)).append(", ")
                .append("OPEN=").append(ops.getOrDefault("OPEN", 0)).append(", ")
                .append("CLOSE=").append(ops.getOrDefault("CLOSE", 0)).append(", ")
                .append("CALL=").append(ops.getOrDefault("CALL", 0)).append(", ")
                .append("PERFORM=").append(ops.getOrDefault("PERFORM", 0));

        if (question != null && !question.isBlank()) {
            sb.append(System.lineSeparator());
            sb.append("質問への補足: ").append(question).append(" の観点で上記要素を重点確認してください。");
        }

        return sb.toString();
    }
}
