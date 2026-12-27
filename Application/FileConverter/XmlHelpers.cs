// <copyright file="XmlHelpers.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter
{
    using System.Xml;
    using System.Xml.Serialization;

    public class XmlHelpers
    {
        public static void LoadFromFile<T>(string root, string path, out T deserializedObject)
        {
            FileConverterExtension.XmlHelpers.LoadFromFile(root, path, out deserializedObject);

            if (deserializedObject is IXmlSerializable xmlSerializableObject)
            {
                xmlSerializableObject.OnDeserializationComplete();
            }
        }
        
        public static void LoadFromResource<T>(string root, string resourceName, out T deserializedObject)
        {
            // Not in the extension: its previous dll can still be there at the end of an upgrade, when the explorer uses it.
            XmlSerializer serializer = new XmlSerializer(typeof(T), new XmlRootAttribute(root));
            XmlReaderSettings xmlReaderSettings = new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true };
            using (System.IO.Stream stream = typeof(XmlHelpers).Assembly.GetManifestResourceStream(resourceName))
            using (XmlReader xmlReader = XmlReader.Create(stream, xmlReaderSettings))
            {
                deserializedObject = (T)serializer.Deserialize(xmlReader);
            }

            if (deserializedObject is IXmlSerializable xmlSerializableObject)
            {
                xmlSerializableObject.OnDeserializationComplete();
            }
        }

        public static void SaveToFile<T>(string root, string path, T objectToSerialize)
        {
            try
            {
                FileConverterExtension.XmlHelpers.SaveToFile(root, path, objectToSerialize);
            }
            catch (System.Exception exception)
            {
                Diagnostics.Debug.LogError("Fail to save asset of type '" + typeof(T) + "'. The following exception was raised:\n " + exception.Message);
            }
        }
    }
}