       IDENTIFICATION DIVISION.
       PROGRAM-ID. SAMPLE01.

       ENVIRONMENT DIVISION.
       INPUT-OUTPUT SECTION.
       FILE-CONTROL.
           SELECT INFILE ASSIGN TO 'IN.DAT'.
           SELECT OUTFILE ASSIGN TO 'OUT.DAT'.

       DATA DIVISION.
       FILE SECTION.
       FD  INFILE.
       01  IN-REC         PIC X(80).
       FD  OUTFILE.
       01  OUT-REC        PIC X(80).

       WORKING-STORAGE SECTION.
       01  END-FLAG       PIC X VALUE 'N'.

       PROCEDURE DIVISION.
           OPEN INPUT INFILE
                OUTPUT OUTFILE.

           PERFORM UNTIL END-FLAG = 'Y'
               READ INFILE
                   AT END
                       MOVE 'Y' TO END-FLAG
                   NOT AT END
                       CALL 'PGM001'
                       WRITE OUT-REC
               END-READ
           END-PERFORM.

           CLOSE INFILE OUTFILE.
           STOP RUN.
