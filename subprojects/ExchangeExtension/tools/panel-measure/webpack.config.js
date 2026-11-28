const path = require("path");

/**
 * Offline layout-audit bundle for the 金融监管 (ExchangeExtension) UI.
 *
 * Bundles the REAL panel (ExtensionPanel.tsx + styles.css with the SAME css-loader
 * module hashing as the game build) plus stand-ins for `cs2/api`, so a real
 * Chromium layout engine can measure every tab at three viewport tiers.
 *
 * __dirname = <repo>\subprojects\ExchangeExtension\tools\panel-measure
 */

const NODE_MODULES = path.resolve(__dirname, "..", "..", "..", "..", "ui", "node_modules");
const UI_SRC = path.resolve(__dirname, "..", "..", "ui", "src");
const SHARED_SRC = path.resolve(__dirname, "..", "..", "..", "..", "ui", "src");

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
    },
  },
  resolveLoader: {
    modules: [NODE_MODULES, "node_modules"],
  },
  plugins: [new MiniCssExtractPlugin({ filename: "[name].css" })],
};
