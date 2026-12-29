package com.materia.pos.sale

import android.content.Context
import android.print.PrintAttributes
import android.print.PrintManager
import android.webkit.WebView
import android.webkit.WebViewClient

/** Opens Android's print dialog, which covers every printer with a print service, and PDF. */
fun printDocument(context: Context, document: PrintDocument) {
    val webView = WebView(context)
    webView.webViewClient = object : WebViewClient() {
        override fun onPageFinished(view: WebView, url: String?) {
            val attributes = PrintAttributes.Builder()
                .setMediaSize(
                    PrintAttributes.MediaSize(
                        "materia_${document.widthMils}x${document.heightMils}",
                        document.title,
                        document.widthMils,
                        document.heightMils,
                    ),
                )
                .setMinMargins(PrintAttributes.Margins.NO_MARGINS)
                .build()
            context.getSystemService(PrintManager::class.java)
                .print(document.title, view.createPrintDocumentAdapter(document.title), attributes)
        }
    }
    webView.loadDataWithBaseURL(null, document.html, "text/html", "UTF-8", null)
}
