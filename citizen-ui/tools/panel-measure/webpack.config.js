const path = require("path");

/**
 * Offline layout-audit bundle for the CITIZEN FINANCE UI.
 *
 * Bundles the REAL panel component (CitizenFinancePanel.tsx + styles.css with the
 * SAME css-loader module hashing as the game build) together with stand-ins for
 * `cs2/api`, `cs2/l10n`, `cs2/ui`, `cs2/bindings`, so a real Chromium layout
 * engine can measure every block at three viewport tiers.
 *
 * __dirname = <repo>\citizen-ui\tools\panel-measure
 */

const NODE_MODULES = path.resolve(__dirname, "..", "..", "node_modules");
const UI_SRC = path.resolve(__dirname, "..", "..", "src");
const SHARED_SRC = path.resolve(__dirname, "..", "..", "..", "ui", "src");

const MiniCssExtractPlugin = require(path.join(NODE_MODULES, "mini-css-extract-plugin"));

module.exports = {
  mode: "development",
  devtool: false,
  stats: "errors-warnings",
  entry: {
    measure: path.join(__dirname, "entry.tsx"),
  },
  output: {
    path: path.join(__dirname, "build"),
    filename: "[name].js",
    clean: true,
  },
  module: {
    rules: [
      {
        test: /\.tsx?$/,
        use: {
          loader: "ts-loader",
          options: {
            configFile: path.join(__dirname, "tsconfig.json"),
            transpileOnly: true,
          },
        },
        exclude: /node_modules/,
      },
      {
        test: /\.s?css$/,
        include: [UI_SRC, SHARED_SRC],
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              importLoaders: 1,
              modules: {
                exportLocalsConvention: "camelCase",
                // 与 citizen-ui/webpack.config.js 逐字一致 ⇒ class 哈希是真实的。
                localIdentName: "[local]_[hash:base64:3]",
              },
            },
          },
        ],
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: [NODE_MODULES, SHARED_SRC, UI_SRC, "node_modules"],
    alias: {
      "cs2/api": path.join(__dirname, "cs2-api-stub.tsx"),
      "cs2/l10n": path.join(__dirname, "cs2-l10n-stub.ts"),
      "cs2/ui": path.join(__dirname, "cs2-ui-stub.tsx"),
      "cs2/bindings": path.join(__dirname, "cs2-bindings-stub.ts"),
    },
  },
  resolveLoader: {
    modules: [NODE_MODULES, "node_modules"],
  },
  plugins: [new MiniCssExtractPlugin({ filename: "[name].css" })],
};
