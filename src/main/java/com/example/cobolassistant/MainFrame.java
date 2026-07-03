package com.example.cobolassistant;

import javax.swing.BorderFactory;
import javax.swing.JButton;
import javax.swing.JFileChooser;
import javax.swing.JFrame;
import javax.swing.JLabel;
import javax.swing.JOptionPane;
import javax.swing.JPanel;
import javax.swing.JScrollPane;
import javax.swing.JTextArea;
import javax.swing.JTextField;
import javax.swing.SwingConstants;
import javax.swing.filechooser.FileNameExtensionFilter;
import java.awt.BorderLayout;
import java.awt.Dimension;
import java.awt.FlowLayout;
import java.awt.Font;
import java.io.File;
import java.io.IOException;

/**
 * Main GUI screen for COBOL Assistant.
 *
 * Screen structure:
 * - File selection area
 * - Selected file display
 * - Question input
 * - Analyze button
 * - Result area
 */
public class MainFrame extends JFrame {

    private final JTextField selectedFileField;
    private final JTextField questionField;
    private final JTextArea resultArea;

    private final CobolParser cobolParser;
    private final SummaryGenerator summaryGenerator;
    private final TestCaseGenerator testCaseGenerator;

    public MainFrame() {
        this.cobolParser = new CobolParser();
        this.summaryGenerator = new SummaryGenerator();
        this.testCaseGenerator = new TestCaseGenerator();

        setTitle("COBOL Assistant");
        setDefaultCloseOperation(JFrame.EXIT_ON_CLOSE);
        setSize(980, 700);
        setLocationRelativeTo(null);
        setLayout(new BorderLayout(8, 8));

        JLabel titleLabel = new JLabel("COBOL Assistant", SwingConstants.CENTER);
        titleLabel.setFont(new Font(Font.SANS_SERIF, Font.BOLD, 26));
        titleLabel.setBorder(BorderFactory.createEmptyBorder(10, 10, 10, 10));
        add(titleLabel, BorderLayout.NORTH);

        JPanel centerPanel = new JPanel(new BorderLayout(8, 8));
        centerPanel.setBorder(BorderFactory.createEmptyBorder(8, 12, 12, 12));

        JPanel topPanel = new JPanel(new BorderLayout(8, 8));

        JPanel filePanel = new JPanel(new FlowLayout(FlowLayout.LEFT));
        JButton selectButton = new JButton("ファイル選択");
        selectedFileField = new JTextField(56);
        selectedFileField.setEditable(false);
        filePanel.add(selectButton);
        filePanel.add(selectedFileField);

        JPanel questionPanel = new JPanel(new FlowLayout(FlowLayout.LEFT));
        JLabel questionLabel = new JLabel("質問入力:");
        questionField = new JTextField(64);
        questionField.setText("このCOBOLの処理概要を教えてください");
        questionPanel.add(questionLabel);
        questionPanel.add(questionField);

        topPanel.add(filePanel, BorderLayout.NORTH);
        topPanel.add(questionPanel, BorderLayout.SOUTH);

        JPanel actionPanel = new JPanel(new FlowLayout(FlowLayout.LEFT));
        JButton analyzeButton = new JButton("解析ボタン");
        actionPanel.add(analyzeButton);

        JPanel inputPanel = new JPanel(new BorderLayout(8, 8));
        inputPanel.add(topPanel, BorderLayout.NORTH);
        inputPanel.add(actionPanel, BorderLayout.SOUTH);

        resultArea = new JTextArea();
        resultArea.setEditable(false);
        resultArea.setLineWrap(true);
        resultArea.setWrapStyleWord(true);
        JScrollPane scrollPane = new JScrollPane(resultArea);
        scrollPane.setPreferredSize(new Dimension(920, 510));
        scrollPane.setBorder(BorderFactory.createTitledBorder("結果表示エリア"));

        centerPanel.add(inputPanel, BorderLayout.NORTH);
        centerPanel.add(scrollPane, BorderLayout.CENTER);

        add(centerPanel, BorderLayout.CENTER);

        selectButton.addActionListener(e -> onSelectFile());
        analyzeButton.addActionListener(e -> onAnalyze());
    }

    private void onSelectFile() {
        JFileChooser chooser = new JFileChooser();
        chooser.setDialogTitle("COBOLファイルを選択してください");
        chooser.setFileFilter(new FileNameExtensionFilter("COBOL Files (*.cbl, *.cob, *.cpy)", "cbl", "cob", "cpy"));

        int result = chooser.showOpenDialog(this);
        if (result == JFileChooser.APPROVE_OPTION) {
            File file = chooser.getSelectedFile();
            selectedFileField.setText(file.getAbsolutePath());
        }
    }

    private void onAnalyze() {
        String path = selectedFileField.getText();
        String question = questionField.getText();

        if (path == null || path.isBlank()) {
            JOptionPane.showMessageDialog(this, "解析するファイルを選択してください。", "入力エラー", JOptionPane.WARNING_MESSAGE);
            return;
        }

        try {
            String source = FileUtil.readFile(path);
            CobolParser.ParseResult parseResult = cobolParser.parse(source);

            String summary = summaryGenerator.generateSummary(parseResult, question);
            String testViewpoints = testCaseGenerator.generateViewpoints(parseResult);

            String output = buildOutput(parseResult, summary, testViewpoints);
            resultArea.setText(output);
            resultArea.setCaretPosition(0);
        } catch (IllegalArgumentException ex) {
            JOptionPane.showMessageDialog(this, ex.getMessage(), "入力エラー", JOptionPane.ERROR_MESSAGE);
        } catch (IOException ex) {
            JOptionPane.showMessageDialog(this, "ファイル読み込みに失敗しました: " + ex.getMessage(), "I/Oエラー", JOptionPane.ERROR_MESSAGE);
        } catch (Exception ex) {
            JOptionPane.showMessageDialog(this, "予期しないエラーが発生しました: " + ex.getMessage(), "システムエラー", JOptionPane.ERROR_MESSAGE);
        }
    }

    private String buildOutput(CobolParser.ParseResult result, String summary, String testViewpoints) {
        StringBuilder sb = new StringBuilder();
        sb.append("========== COBOL解析結果 ==========").append(System.lineSeparator());
        sb.append("1. プログラム名").append(System.lineSeparator());
        sb.append("- ").append(result.programName()).append(System.lineSeparator()).append(System.lineSeparator());

        sb.append("2. CALL先一覧").append(System.lineSeparator());
        if (result.callTargets().isEmpty()) {
            sb.append("- なし").append(System.lineSeparator());
        } else {
            for (String call : result.callTargets()) {
                sb.append("- ").append(call).append(System.lineSeparator());
            }
        }
        sb.append(System.lineSeparator());

        sb.append("3. COPY句一覧").append(System.lineSeparator());
        if (result.copyBooks().isEmpty()) {
            sb.append("- なし").append(System.lineSeparator());
        } else {
            for (String copy : result.copyBooks()) {
                sb.append("- ").append(copy).append(System.lineSeparator());
            }
        }
        sb.append(System.lineSeparator());

        sb.append("4. ファイル定義一覧 (SELECT / FD)").append(System.lineSeparator());
        sb.append("- SELECT句").append(System.lineSeparator());
        if (result.selectFiles().isEmpty()) {
            sb.append("  - なし").append(System.lineSeparator());
        } else {
            for (String select : result.selectFiles()) {
                sb.append("  - ").append(select).append(System.lineSeparator());
            }
        }
        sb.append("- FD句").append(System.lineSeparator());
        if (result.fdFiles().isEmpty()) {
            sb.append("  - なし").append(System.lineSeparator());
        } else {
            for (String fd : result.fdFiles()) {
                sb.append("  - ").append(fd).append(System.lineSeparator());
            }
        }
        sb.append(System.lineSeparator());

        sb.append("5. 処理概要").append(System.lineSeparator());
        sb.append(summary).append(System.lineSeparator()).append(System.lineSeparator());

        sb.append("6. 試験観点").append(System.lineSeparator());
        sb.append(testViewpoints).append(System.lineSeparator());

        return sb.toString();
    }
}
