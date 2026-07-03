import dash
from dash import Dash, html, dcc, Input, Output
import plotly.express as px
import pandas as pd

# Sample dashboard data
DATA = pd.DataFrame({
    'Category': ['A', 'B', 'C', 'D'],
    'Value': [10, 15, 13, 17]
})

app = Dash(__name__)
app.layout = html.Div(
    [
        html.H1('Simple Dashboard Model'),
        html.P('Choose a category to update the chart and display the selected value.'),
        dcc.Dropdown(
            id='category-dropdown',
            options=[{'label': category, 'value': category} for category in DATA['Category']],
            value='A',
            clearable=False,
        ),
        dcc.Graph(id='value-chart'),
        html.Div(id='selected-output', style={'marginTop': '20px', 'fontWeight': 'bold'}),
    ],
    style={'fontFamily': 'Arial, sans-serif', 'maxWidth': '720px', 'margin': '0 auto', 'padding': '24px'},
)

@app.callback(
    Output('value-chart', 'figure'),
    Output('selected-output', 'children'),
    Input('category-dropdown', 'value'),
)
def update_dashboard(selected_category):
    filtered = DATA[DATA['Category'] == selected_category]
    figure = px.bar(
        filtered,
        x='Category',
        y='Value',
        title=f'Value for category {selected_category}',
        labels={'Value': 'Value', 'Category': 'Category'},
    )
    figure.update_layout(transition_duration=250)
    return figure, f'Selected category: {selected_category}'

if __name__ == '__main__':
    app.run_server(debug=True, port=8050)
