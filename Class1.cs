using DriveWorks.Components;
using DriveWorks.Components.Tasks;
using DriveWorks.Forms.DataModel;
using DriveWorks.Reporting;
using DriveWorks.SolidWorks;
using DriveWorks.SolidWorks.Generation;
using DriveWorks.SolidWorks.Generation.Proxies;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Titan.Rules.Execution;


namespace PoCInsertNonSOLIDWORKSComponent
{

    [GenerationTask("Insert Component (Supporting non-SOLIDWORKS)",
                    "Version of Insert Component that supports inserting non-SOLIDWORKS models per DE-4775",
                    "embedded://PoCInsertNonSOLIDWORKSComponent.ImportComponentsPlain16.png",
                    "Sherpa Tasks",
                    GenerationTaskScope.Assemblies)]
    public class InsertComponentGenerationTask : GenerationTask
    {

        private const string COMPONENT_NAME_PARAM_NAME = "Filename";
        private const string CONFIGURATION_NAME_PARAM_NAME = "Configuration";

        public override ComponentTaskParameterInfo[] Parameters => new ComponentTaskParameterInfo[]
        {
            new ComponentTaskParameterInfo(COMPONENT_NAME_PARAM_NAME,
                                           "File Path",
                                           "File Path Description",
                                           "General"),
            new ComponentTaskParameterInfo(CONFIGURATION_NAME_PARAM_NAME,
                                            "Configuration",
                                            "Configuration Description",
                                            "General")
        };


        public override void Execute(SldWorksModelProxy model, ReleasedComponent component, GenerationSettings generationSettings)
        {
            string insertFileName = null;
            var assemblyTitle = model.Model.GetTitle();

            // make sure we have a file name
            if(!this.Data.TryGetParameterValue(COMPONENT_NAME_PARAM_NAME, true, ref insertFileName))
            {
                this.SetExecutionResult(TaskExecutionResult.SuccessWithWarnings, "NoFileName");
                return;
            }

            // Now make sure the file exists
            if(!File.Exists(insertFileName))
            {
                this.SetExecutionResult(TaskExecutionResult.Failed, $"FileDoesntExist '{insertFileName}'");
                return;
            }

            // Note: We don't care if the configuration is empty, we'll just use the default configuration
            string configuration = string.Empty;
            this.Data.TryGetParameterValue(CONFIGURATION_NAME_PARAM_NAME, ref configuration);

            var errors = 0;
            var warnings = 0;

            ModelDoc2 insertedModelDoc = null;

            try
            {
                // Retrieve the document type so we can pass it to OpenDoc
                swDocumentTypes_e modelType;
                if (string.Equals(Path.GetExtension(insertFileName), ".sldprt", StringComparison.OrdinalIgnoreCase))
                {
                    DocumentSpecification swDocSpecification = (DocumentSpecification)model.Application.Instance.GetOpenDocSpec(insertFileName);
                    swDocSpecification.AutoRepair = true;
                    swDocSpecification.Silent = true;
                    swDocSpecification.InteractiveAdvancedOpen = false;
                    swDocSpecification.ConfigurationName = configuration;
                    swDocSpecification.CriticalDataRepair = true;
                    swDocSpecification.DocumentType = (int)swDocumentTypes_e.swDocPART;
                    swDocSpecification.FileName = insertFileName;
                    swDocSpecification.InteractiveComponentSelection = false;
                    insertedModelDoc = (ModelDoc2)model.Application.Instance.OpenDoc7(swDocSpecification);
                    errors = swDocSpecification.Error;
                    warnings = swDocSpecification.Warning;

                    //modelType = swDocumentTypes_e.swDocPART;
                    //insertedModelDoc = model.Application.Instance.OpenDoc6(insertFileName, (int)modelType, 0, "", ref errors, ref warnings);
                }
                else if (string.Equals(Path.GetExtension(insertFileName), ".sldasm", StringComparison.OrdinalIgnoreCase))
                {
                    modelType = swDocumentTypes_e.swDocASSEMBLY;
                    insertedModelDoc = model.Application.Instance.OpenDoc6(insertFileName, (int)modelType, 0, "", ref errors, ref warnings);
                }
                else
                {
                    // In order to try to support non-SOLIDWORKS files, we'll try to open it as an assembly and as a part
                    modelType = swDocumentTypes_e.swDocPART;
                    DocumentSpecification swDocSpecification = (DocumentSpecification)model.Application.Instance.GetOpenDocSpec(insertFileName);
                    swDocSpecification.AutoRepair = true;
                    swDocSpecification.Silent = true;
                    swDocSpecification.InteractiveAdvancedOpen = false;
                    swDocSpecification.ConfigurationName = configuration;
                    swDocSpecification.CriticalDataRepair = true;
                    swDocSpecification.DocumentType = (int)swDocumentTypes_e.swDocPART;
                    swDocSpecification.FileName = insertFileName;
                    swDocSpecification.InteractiveComponentSelection = false;
                    insertedModelDoc = (ModelDoc2)model.Application.Instance.OpenDoc7(swDocSpecification);
                    errors = swDocSpecification.Error;
                    warnings = swDocSpecification.Warning;
                    if (insertedModelDoc == null || errors != 0)
                    {
                        swDocSpecification.DocumentType = (int)swDocumentTypes_e.swDocASSEMBLY;
                        insertedModelDoc = (ModelDoc2)model.Application.Instance.OpenDoc7(swDocSpecification);
                        errors = swDocSpecification.Error;
                        warnings = swDocSpecification.Warning;
                    }
                    if (insertedModelDoc == null || errors != 0)
                    {
                        this.SetExecutionResult(TaskExecutionResult.Failed, $"InsertComponentTaskUnsupportedModelType = '{insertFileName}' (Errors = {errors}, Warnings = {warnings})");
                        return;
                    }
                }

                if (errors != 0)
                {
                    this.Report.WriteEntry(ReportingLevel.Normal,
                                     ReportEntryType.Error,
                                     "Insert Component",
                                     insertFileName,
                                     $"InsertComponentTaskOpenDocError - {errors}",
                                     null);
                }

                // There is no point reporting on Already Open warnings, this is a very common warning if the user
                // is inserting the same model multiple times
                if (warnings != 0 && warnings != (int)swFileLoadWarning_e.swFileLoadWarning_AlreadyOpen)
                {
                    this.Report.WriteEntry(ReportingLevel.Normal,
                                     ReportEntryType.Warning,
                                     "Insert Component",
                                     insertFileName,
                                     $"InsertComponentTaskOpenDocWarning - {warnings}",
                                     null);
                }

                if (insertedModelDoc == null)
                {
                    this.SetExecutionResult(TaskExecutionResult.Failed, $"InsertComponentTaskOpenDocFailed - {insertFileName}");
                    return;
                }

                // Reset errors so that we can reuse the same variable
                errors = 0;
                warnings = 0;

                model.Application.Instance.ActivateDoc3(assemblyTitle, false, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, errors);

                Component2 insertedComponent = null;
                try
                {

                    insertedComponent = model.Assembly.AddComponent5(insertFileName, (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig, "", false, "", -1, -1, -1);

                    if (insertedComponent == null)
                    {
                        this.SetExecutionResult(TaskExecutionResult.Failed, $"InsertComponentTaskInsertFailed - {insertFileName}");
                        return;
                    }

                    var insertedComponentName = insertedComponent.Name2;

                    model.Model.ClearSelection2(true);
                    model.Extension.SelectByID2(insertedComponentName + "@" + Path.GetFileNameWithoutExtension(assemblyTitle), "COMPONENT", 0, 0, 0, false, 0, null, 0);

                    // When you insert a component into the assembly, SOLIDWORKS automatically fixes it
                    // Unfix it so that people can do things like mate this component (if they so wish!)
                    model.Assembly.UnfixComponent();

                    if (!String.IsNullOrEmpty(configuration))
                    {
                        insertedComponent.ReferencedConfiguration = configuration;

                        if (String.Equals(configuration, insertedComponent.ReferencedConfiguration, StringComparison.OrdinalIgnoreCase))
                        {
                            this.Report.WriteEntry(ReportingLevel.Minimal,
                                         ReportEntryType.Information,
                                         "Insert Component",
                                         insertFileName,
                                         $"InsertComponentTaskConfigurationActivated - {configuration}",
                                         null);
                        }
                    }
                    else
                    {
                        this.Report.WriteEntry(ReportingLevel.Normal,
                                     ReportEntryType.Warning,
                                     "Insert Component",
                                     insertFileName,
                                     $"InsertComponentTaskConfigurationNotSet - {configuration}",
                                     null);
                    }

                    model.Model.WindowRedraw();

                    model.Application.Instance.CloseDoc(insertFileName);

                    this.SetExecutionResult(TaskExecutionResult.Success, $"InsertComponentTaskSuccess - {insertFileName}");
                }
                finally
                {
                    if (insertedComponent != null)
                    {
                        Marshal.ReleaseComObject(insertedComponent);
                    }
                }
            }
            finally
            {
                if (insertedModelDoc != null)
                {
                    Marshal.ReleaseComObject(insertedModelDoc);
                }
            }
        }

    }
}
