package com.example.cobolassistant;

import javax.swing.SwingUtilities;

/**
 * Application entry point.
 * This class only starts the GUI, keeping responsibilities simple.
 */
public class Main {

    public static void main(String[] args) {
        SwingUtilities.invokeLater(() -> {
            MainFrame frame = new MainFrame();
            frame.setVisible(true);
        });
    }
}
